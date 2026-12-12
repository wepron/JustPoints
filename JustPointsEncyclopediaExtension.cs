using Bannerlord.UIExtenderEx.Attributes;
using Bannerlord.UIExtenderEx.Prefabs2;
using Bannerlord.UIExtenderEx.ViewModels;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.ViewModelCollection.Encyclopedia.Pages;
using TaleWorlds.Library;
using TaleWorlds.Localization;

namespace JustPoints
{
    [PrefabExtension("EncyclopediaHeroPage", "descendant::Widget[@Id='InfoContainer']")]
    public sealed class EncyclopediaHeroPageCombatStatsPatch : PrefabExtensionInsertPatch
    {
        public override InsertType Type => InsertType.Append;

        [PrefabExtensionFileName(false)]
        public string PatchFileName => "EncyclopediaHeroPageCombatStats";
    }



    [ViewModelMixin(nameof(EncyclopediaHeroPageVM.RefreshValues))]
    public sealed class EncyclopediaHeroPageCombatStatsMixin : BaseViewModelMixin<EncyclopediaHeroPageVM>
    {
        private bool _isCombatStatsVisible;
        private string _combatStatsTitleText = string.Empty;
        private string _combatStatsBodyText = string.Empty;

        public EncyclopediaHeroPageCombatStatsMixin(EncyclopediaHeroPageVM vm) : base(vm)
        {
            RefreshCombatStats();
        }

        public override void OnRefresh()
        {
            base.OnRefresh();
            RefreshCombatStats();
        }

        private void RefreshCombatStats()
        {
            try
            {
                var settings = JustPointsSettings.Instance;
                Hero hero = ViewModel?.Obj as Hero;

                if (settings == null || !settings.EnableMod || !settings.ShowCombatStatsInEncyclopedia ||
                    hero == null || hero.Clan != Hero.MainHero?.Clan)
                {
                    IsCombatStatsVisible = false;
                    CombatStatsTitleText = string.Empty;
                    CombatStatsBodyText = string.Empty;
                    return;
                }

                CombatStatsTitleText = new TextObject("{=JP_StatSectionTitle}Combat Statistics").ToString();
                CombatStatsBodyText = BuildCombatStatsBody(hero, settings);
                IsCombatStatsVisible = !string.IsNullOrEmpty(CombatStatsBodyText);

                // <-- ВОТ ЭТУ СТРОЧКУ ДОБАВЬ:
                JustPointsLogger.Info($"EncyclopediaMixin refreshed for '{hero.Name}': Visible={IsCombatStatsVisible}, Title='{CombatStatsTitleText}'");
            }
            catch (Exception ex)
            {
                JustPointsLogger.Error("EncyclopediaHeroPageCombatStatsMixin.RefreshCombatStats", ex);
                IsCombatStatsVisible = false;
            }
        }


        private static string FormatWinrate(int wins, int total)
        {
            double rate = total > 0 ? (double)wins * 100.0 / total : 0.0;
            return rate.ToString("0.0", CultureInfo.InvariantCulture);
        }

        private static string BuildCombatStatsBody(Hero hero, JustPointsSettings settings)
        {
            HeroCombatData d = settings.TryGetHeroData(hero) ?? new HeroCombatData();

            int battles = d.StatBattles;
            int wins = d.StatWins;
            int losses = d.StatLosses;
            int kills = d.StatKills;
            int knockouts = d.StatKO;
            int heroesDefeated = d.StatHeroesDefeated;
            int downs = d.StatDowns;
            int bestBattle = d.StatBestBattle;
            int bestStreak = d.StatBestStreak;
            int curStreak = d.StatCurStreak;

            int killsRank = JustPointsProgression.GetClanKillsRank(hero);
            int koRank = JustPointsProgression.GetClanKnockoutsRank(hero);

            int totalTakedowns = kills + knockouts;
            double avgPerBattle = battles > 0 ? (double)totalTakedowns / battles : 0.0;
            string avgStr = avgPerBattle.ToString("0.0", CultureInfo.InvariantCulture);

            double kdValue = downs > 0 ? (double)totalTakedowns / downs : totalTakedowns;
            string kdStr = kdValue.ToString("0.0", CultureInfo.InvariantCulture);

            double lethalityPct = totalTakedowns > 0 ? (double)kills * 100.0 / totalTakedowns : 0.0;
            string lethalityStr = lethalityPct.ToString("0.0", CultureInfo.InvariantCulture);

            var lines = new List<string>();

            // БЛОК 1: Общая боевая статистика
            var battlesLine = new TextObject("{=JP_StatBattles}• Total battles: {TOTAL} (wins: {WINS}, losses: {LOSSES})");
            battlesLine.SetTextVariable("TOTAL", battles);
            battlesLine.SetTextVariable("WINS", wins);
            battlesLine.SetTextVariable("LOSSES", losses);
            lines.Add(battlesLine.ToString());

            var winrateLine = new TextObject("{=JP_StatWinrate}• Win rate: {RATE}%");
            winrateLine.SetTextVariable("RATE", FormatWinrate(wins, battles));
            lines.Add(winrateLine.ToString());

            var killsLine = new TextObject("{=JP_StatKills}• Enemies killed: {COUNT} (#{RANK} in clan)");
            killsLine.SetTextVariable("COUNT", kills);
            killsLine.SetTextVariable("RANK", killsRank);
            lines.Add(killsLine.ToString());

            var koLine = new TextObject("{=JP_StatKnockouts}• Enemies knocked out: {COUNT} (#{RANK} in clan)");
            koLine.SetTextVariable("COUNT", knockouts);
            koLine.SetTextVariable("RANK", koRank);
            lines.Add(koLine.ToString());

            var heroesLine = new TextObject("{=JP_StatHeroesDefeated}• Lords and heroes defeated: {COUNT}");
            heroesLine.SetTextVariable("COUNT", heroesDefeated);
            lines.Add(heroesLine.ToString());

            var avgLine = new TextObject("{=JP_StatAvgTakedowns}• Average takedowns per battle: {AVG}");
            avgLine.SetTextVariable("AVG", avgStr);
            lines.Add(avgLine.ToString());

            var kdLine = new TextObject("{=JP_StatKD}• Takedowns to knockouts ratio (K/D): {KD}");
            kdLine.SetTextVariable("KD", kdStr);
            lines.Add(kdLine.ToString());

            var lethalityLine = new TextObject("{=JP_StatLethality}• Lethal strike share (lethality): {RATE}%");
            lethalityLine.SetTextVariable("RATE", lethalityStr);
            lines.Add(lethalityLine.ToString());

            var downsLine = new TextObject("{=JP_StatDowns}• Times knocked out: {COUNT}");
            downsLine.SetTextVariable("HERO.GENDER", hero.IsFemale ? 1 : 0);
            downsLine.SetTextVariable("COUNT", downs);
            lines.Add(downsLine.ToString());

            var bestBattleLine = new TextObject("{=JP_StatBestBattle}• Best takedown streak in 1 battle: {COUNT}");
            bestBattleLine.SetTextVariable("COUNT", bestBattle);
            lines.Add(bestBattleLine.ToString());

            var bestStreakLine = new TextObject("{=JP_StatBestStreak}• Best takedown streak without knockout: {BEST} (current: {CUR})");
            bestStreakLine.SetTextVariable("BEST", bestStreak);
            bestStreakLine.SetTextVariable("CUR", curStreak);
            lines.Add(bestStreakLine.ToString());

            var bonusFocusLine = new TextObject("{=JP_StatBonusFocus}• Just Points bonus (focus points): +{COUNT}");
            bonusFocusLine.SetTextVariable("COUNT", d.BonusFocusAwarded);
            lines.Add(bonusFocusLine.ToString());

            var bonusAttrLine = new TextObject("{=JP_StatBonusAttr}• Just Points bonus (attribute points): +{COUNT}");
            bonusAttrLine.SetTextVariable("COUNT", d.BonusAttrAwarded);
            lines.Add(bonusAttrLine.ToString());

            // БЛОК 2: Нейтрализации по тирам врагов (если есть)
            if (d.TierTakedowns != null && d.TierTakedowns.Any(kvp => kvp.Value > 0))
            {
                lines.Add(string.Empty);
                lines.Add(new TextObject("{=JP_StatTiersHeader}Takedowns by enemy tier:").ToString());

                foreach (var tierKvp in d.TierTakedowns.OrderBy(k => k.Key))
                {
                    if (tierKvp.Value <= 0) continue;
                    var tierLine = new TextObject("{=JP_StatTierRow}• Tier {TIER}: {COUNT}");
                    tierLine.SetTextVariable("TIER", tierKvp.Key);
                    tierLine.SetTextVariable("COUNT", tierKvp.Value);
                    lines.Add(tierLine.ToString());
                }
            }

            // БЛОК 3: Командование отрядом и Военная летопись (ТОЛЬКО для лидеров отрядов и караванов)
            int cmdTotal = d.CommanderWins + d.CommanderLosses;
            if (cmdTotal > 0)
            {
                lines.Add(string.Empty);
                lines.Add(new TextObject("{=JP_CommanderHeader}Party command:").ToString());

                var cmdLine = new TextObject("{=JP_CommanderBattles}• Battles as party leader: {TOTAL} — wins: {WINS}, losses: {LOSSES} (win rate: {RATE}%)");
                cmdLine.SetTextVariable("TOTAL", cmdTotal);
                cmdLine.SetTextVariable("WINS", d.CommanderWins);
                cmdLine.SetTextVariable("LOSSES", d.CommanderLosses);
                cmdLine.SetTextVariable("RATE", FormatWinrate(d.CommanderWins, cmdTotal));
                lines.Add(cmdLine.ToString());

                lines.Add(string.Empty);
                lines.Add(new TextObject("{=JP_ChronicleHeader}War chronicle (as party leader):").ToString());

                int fieldAtkTotal = d.FieldAttackWins + d.FieldAttackLosses;
                var fieldAtkLine = new TextObject("{=JP_ChronicleFieldAtk}• Field battles (attack): {TOTAL} — wins: {WINS}, losses: {LOSSES} (win rate: {RATE}%)");
                fieldAtkLine.SetTextVariable("TOTAL", fieldAtkTotal);
                fieldAtkLine.SetTextVariable("WINS", d.FieldAttackWins);
                fieldAtkLine.SetTextVariable("LOSSES", d.FieldAttackLosses);
                fieldAtkLine.SetTextVariable("RATE", FormatWinrate(d.FieldAttackWins, fieldAtkTotal));
                lines.Add(fieldAtkLine.ToString());

                int fieldDefTotal = d.FieldDefenseWins + d.FieldDefenseLosses;
                var fieldDefLine = new TextObject("{=JP_ChronicleFieldDef}• Field battles (defense): {TOTAL} — wins: {WINS}, losses: {LOSSES} (win rate: {RATE}%)");
                fieldDefLine.SetTextVariable("TOTAL", fieldDefTotal);
                fieldDefLine.SetTextVariable("WINS", d.FieldDefenseWins);
                fieldDefLine.SetTextVariable("LOSSES", d.FieldDefenseLosses);
                fieldDefLine.SetTextVariable("RATE", FormatWinrate(d.FieldDefenseWins, fieldDefTotal));
                lines.Add(fieldDefLine.ToString());
                int siegeAtkTotal = d.SiegeAttackWins + d.SiegeAttackLosses;
                var siegeAtkLine = new TextObject("{=JP_ChronicleSiegeAtk}• Sieges (assault): {TOTAL} — wins: {WINS}, losses: {LOSSES} (win rate: {RATE}%)");
                siegeAtkLine.SetTextVariable("TOTAL", siegeAtkTotal);
                siegeAtkLine.SetTextVariable("WINS", d.SiegeAttackWins);
                siegeAtkLine.SetTextVariable("LOSSES", d.SiegeAttackLosses);
                siegeAtkLine.SetTextVariable("RATE", FormatWinrate(d.SiegeAttackWins, siegeAtkTotal));
                lines.Add(siegeAtkLine.ToString());
                int siegeDefTotal = d.SiegeDefenseWins + d.SiegeDefenseLosses;
                var siegeDefLine = new TextObject("{=JP_ChronicleSiegeDef}• Sieges (defense): {TOTAL} — wins: {WINS}, losses: {LOSSES} (win rate: {RATE}%)");
                siegeDefLine.SetTextVariable("TOTAL", siegeDefTotal);
                siegeDefLine.SetTextVariable("WINS", d.SiegeDefenseWins);
                siegeDefLine.SetTextVariable("LOSSES", d.SiegeDefenseLosses);
                siegeDefLine.SetTextVariable("RATE", FormatWinrate(d.SiegeDefenseWins, siegeDefTotal));
                lines.Add(siegeDefLine.ToString());
                int hideoutTotal = d.HideoutWins + d.HideoutLosses;
                var hideoutLine = new TextObject("{=JP_ChronicleHideouts}• Hideouts: {TOTAL} — cleared: {WINS}, failed: {LOSSES}");
                hideoutLine.SetTextVariable("TOTAL", hideoutTotal);
                hideoutLine.SetTextVariable("WINS", d.HideoutWins);
                hideoutLine.SetTextVariable("LOSSES", d.HideoutLosses);
                lines.Add(hideoutLine.ToString());
            }
            return string.Join("\n", lines);
        }
        [DataSourceProperty]
        public bool IsCombatStatsVisible
        {
            get => _isCombatStatsVisible;
            set
            {
                if (_isCombatStatsVisible != value)
                {
                    _isCombatStatsVisible = value;
                    OnPropertyChangedWithValue(value, nameof(IsCombatStatsVisible));
                }
            }
        }
        [DataSourceProperty]
        public string CombatStatsTitleText
        {
            get => _combatStatsTitleText;
            set
            {
                if (_combatStatsTitleText != value)
                {
                    _combatStatsTitleText = value;
                    OnPropertyChangedWithValue(value, nameof(CombatStatsTitleText));
                }
            }
        }
        [DataSourceProperty]
        public string CombatStatsBodyText
        {
            get => _combatStatsBodyText;
            set
            {
                if (_combatStatsBodyText != value)
                {
                    _combatStatsBodyText = value;
                    OnPropertyChangedWithValue(value, nameof(CombatStatsBodyText));
                }
            }
        }
    }
}