using System;
using System.Collections;
using System.Collections.Generic;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.CharacterDevelopment;
using TaleWorlds.CampaignSystem.Extensions;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;

namespace JustPoints
{
    internal sealed class BattleParticipantRecord
    {
        public bool Participated;
        public bool IsCommander;
        public int Kills;
        public int Knockouts;
        public int HeroesDefeated;
        public int Downs;
        public readonly Dictionary<int, int> TierTakedowns = new Dictionary<int, int>();

        // Хронология внутри одного боя для точного расчёта серии до нокаута:
        // > 0 означает серию нейтрализаций, -1 означает падение (нокаут) героя
        public readonly List<int> Events = new List<int>();

        public void RecordTakedown(bool isKnockout, int victimTier, bool isHeroVictim)
        {
            if (isKnockout) Knockouts++;
            else Kills++;

            if (isHeroVictim)
                HeroesDefeated++;

            int clampedTier = Math.Max(0, victimTier);
            if (TierTakedowns.ContainsKey(clampedTier))
                TierTakedowns[clampedTier]++;
            else
                TierTakedowns[clampedTier] = 1;

            if (Events.Count > 0 && Events[Events.Count - 1] > 0)
                Events[Events.Count - 1]++;
            else
                Events.Add(1);
        }

        public void RecordDown()
        {
            Downs++;
            Events.Add(-1);
        }
    }

    internal static class JustPointsProgression
    {
        public static bool IsClanHeroForCounting(Hero hero)
        {
            if (hero == null) return false;
            if (hero.HeroState == Hero.CharacterStates.Dead) return false;
            if (hero.Clan == null) return false;

            Hero mainHero;
            try { mainHero = Hero.MainHero; }
            catch { return false; }

            if (mainHero == null) return false;
            return hero.Clan == mainHero.Clan;
        }

        public static int GetClanKillsRank(Hero targetHero)
        {
            var settings = JustPointsSettings.Instance;
            if (settings == null || targetHero?.Clan == null) return 1;

            int myKills = settings.TryGetHeroData(targetHero)?.StatKills ?? 0;
            int rank = 1;
            foreach (var h in targetHero.Clan.Heroes)
            {
                if (h == null || h == targetHero || h.HeroState == Hero.CharacterStates.Dead) continue;
                int otherKills = settings.TryGetHeroData(h)?.StatKills ?? 0;
                if (otherKills > myKills)
                    rank++;
            }
            return rank;
        }

        public static int GetClanKnockoutsRank(Hero targetHero)
        {
            var settings = JustPointsSettings.Instance;
            if (settings == null || targetHero?.Clan == null) return 1;

            int myKo = settings.TryGetHeroData(targetHero)?.StatKO ?? 0;
            int rank = 1;
            foreach (var h in targetHero.Clan.Heroes)
            {
                if (h == null || h == targetHero || h.HeroState == Hero.CharacterStates.Dead) continue;
                int otherKo = settings.TryGetHeroData(h)?.StatKO ?? 0;
                if (otherKo > myKo)
                    rank++;
            }
            return rank;
        }

        public static bool CanHeroSpendMoreFocus(Hero hero)
        {
            try
            {
                if (hero?.HeroDeveloper == null) return false;
                int maxFocusPerSkill = 5;
                try
                {
                    var devModel = Campaign.Current?.Models?.CharacterDevelopmentModel;
                    if (devModel != null)
                        maxFocusPerSkill = devModel.MaxFocusPerSkill;
                }
                catch { }

                int remainingCapacity = 0;
                foreach (var skill in Skills.All)
                {
                    if (skill == null) continue;
                    int current = hero.HeroDeveloper.GetFocus(skill);
                    int free = maxFocusPerSkill - current;
                    if (free > 0) remainingCapacity += free;
                }
                return remainingCapacity > 0;
            }
            catch (Exception ex)
            {
                JustPointsLogger.Error($"CanHeroSpendMoreFocus({hero?.StringId ?? "null"})", ex);
                return true;
            }
        }

        public static bool CanHeroSpendMoreAttributes(Hero hero)
        {
            try
            {
                if (hero?.HeroDeveloper == null) return false;
                int maxAttr = 10;
                try
                {
                    var devModel = Campaign.Current?.Models?.CharacterDevelopmentModel;
                    if (devModel != null)
                        maxAttr = devModel.MaxAttribute;
                }
                catch { }

                var attributes = new[]
                {
                    DefaultCharacterAttributes.Vigor,
                    DefaultCharacterAttributes.Control,
                    DefaultCharacterAttributes.Endurance,
                    DefaultCharacterAttributes.Cunning,
                    DefaultCharacterAttributes.Social,
                    DefaultCharacterAttributes.Intelligence,
                };

                int remainingCapacity = 0;
                foreach (var attr in attributes)
                {
                    if (attr == null) continue;
                    int current = hero.GetAttributeValue(attr);
                    int free = maxAttr - current;
                    if (free > 0) remainingCapacity += free;
                }
                return remainingCapacity > 0;
            }
            catch (Exception ex)
            {
                JustPointsLogger.Error($"CanHeroSpendMoreAttributes({hero?.StringId ?? "null"})", ex);
                return true;
            }
        }

        public static void CleanupUnspendablePoints()
        {
            try
            {
                var settings = JustPointsSettings.Instance;
                if (settings == null || !settings.EnableMod) return;
                if (Campaign.Current == null) return;

                Hero mainHero;
                try { mainHero = Hero.MainHero; }
                catch { return; }
                if (mainHero?.Clan == null) return;

                foreach (var hero in mainHero.Clan.Heroes)
                {
                    if (hero == null) continue;
                    if (hero.HeroState == Hero.CharacterStates.Dead) continue;
                    if (hero.HeroDeveloper == null) continue;

                    if (!CanHeroSpendMoreFocus(hero) && hero.HeroDeveloper.UnspentFocusPoints > 0)
                    {
                        JustPointsLogger.Info($"Zeroing unspendable focus points ({hero.HeroDeveloper.UnspentFocusPoints}) for capped hero '{hero.Name}' ({hero.StringId}).");
                        hero.HeroDeveloper.UnspentFocusPoints = 0;
                    }
                    if (!CanHeroSpendMoreAttributes(hero) && hero.HeroDeveloper.UnspentAttributePoints > 0)
                    {
                        JustPointsLogger.Info($"Zeroing unspendable attribute points ({hero.HeroDeveloper.UnspentAttributePoints}) for capped hero '{hero.Name}' ({hero.StringId}).");
                        hero.HeroDeveloper.UnspentAttributePoints = 0;
                    }
                }
            }
            catch (Exception ex)
            {
                JustPointsLogger.Error("CleanupUnspendablePoints", ex);
            }
        }

        public static void ProcessBattleTally(
            MapEvent mapEvent,
            Dictionary<Hero, BattleParticipantRecord> records,
            Dictionary<Hero, BattleSideEnum> heroSides,
            bool isRemoteClanBattle)
        {
            var settings = JustPointsSettings.Instance;
            if (settings == null || !settings.EnableMod)
                return;

            if (mapEvent == null || records == null || records.Count == 0)
                return;

            if (isRemoteClanBattle)
            {
                JustPointsLogger.BlankLine();
                JustPointsLogger.Info(
                    $"Remote clan battle ended: EventType={mapEvent.EventType}, WinningSide={mapEvent.WinningSide}, " +
                    $"Participants={records.Count}");
            }

            Hero mainHero;
            try { mainHero = Hero.MainHero; }
            catch { mainHero = null; }

            BattleSideEnum winningSide = mapEvent.WinningSide;
            MapEvent.BattleTypes battleType = mapEvent.EventType;

            foreach (var kvp in records)
            {
                Hero hero = kvp.Key;
                BattleParticipantRecord rec = kvp.Value;
                if (hero == null || rec == null) continue;

                if (hero.HeroState == Hero.CharacterStates.Dead)
                {
                    JustPointsLogger.Info($"Skipping dead hero '{hero.Name}' ({hero.StringId}).");
                    continue;
                }

                HeroCombatData data = settings.GetOrCreateHeroData(hero);
                if (data == null) continue;

                // 1. Обновляем карьерную статистику боя (независимо от галочек очков)
                bool hadActivity = rec.Participated || rec.Kills > 0 || rec.Knockouts > 0 || rec.Downs > 0;
                if (hadActivity)
                {
                    data.StatBattles++;

                    BattleSideEnum side = BattleSideEnum.None;
                    if (heroSides != null)
                        heroSides.TryGetValue(hero, out side);

                    if (side != BattleSideEnum.None && winningSide != BattleSideEnum.None)
                    {
                        bool won = (side == winningSide);
                        if (won) data.StatWins++;
                        else data.StatLosses++;
                        // Командование отрядом и Военная летопись (только для лидеров отрядов и караванов)
                        if (rec.IsCommander)
                        {
                            if (won) data.CommanderWins++;
                            else data.CommanderLosses++;
                            if (battleType == MapEvent.BattleTypes.Hideout)
                            {
                                if (won) data.HideoutWins++;
                                else data.HideoutLosses++;
                            }
                            else if (battleType == MapEvent.BattleTypes.Siege)
                            {
                                if (side == BattleSideEnum.Attacker)
                                {
                                    if (won) data.SiegeAttackWins++;
                                    else data.SiegeAttackLosses++;
                                }
                                else
                                {
                                    if (won) data.SiegeDefenseWins++;
                                    else data.SiegeDefenseLosses++;
                                }
                            }
                            else
                            {
                                if (side == BattleSideEnum.Attacker)
                                {
                                    if (won) data.FieldAttackWins++;
                                    else data.FieldAttackLosses++;
                                }
                                else
                                {
                                    if (won) data.FieldDefenseWins++;
                                    else data.FieldDefenseLosses++;
                                }
                            }
                        }
                    }
                }
                data.StatKills += rec.Kills;
                data.StatKO += rec.Knockouts;
                data.StatHeroesDefeated += rec.HeroesDefeated;
                data.StatDowns += rec.Downs;
                foreach (var tKvp in rec.TierTakedowns)
                {
                    if (data.TierTakedowns.ContainsKey(tKvp.Key))
                        data.TierTakedowns[tKvp.Key] += tKvp.Value;
                    else
                        data.TierTakedowns[tKvp.Key] = tKvp.Value;
                }
                int battleTakedowns = rec.Kills + rec.Knockouts;
                if (battleTakedowns > data.StatBestBattle)
                    data.StatBestBattle = battleTakedowns;
                // Хронологическое обновление текущей и лучшей серии без нокаута
                int curStreak = data.StatCurStreak;
                int bestStreak = data.StatBestStreak;
                if (rec.Events.Count > 0)
                {
                    foreach (int ev in rec.Events)
                    {
                        if (ev > 0)
                        {
                            curStreak += ev;
                            if (curStreak > bestStreak)
                                bestStreak = curStreak;
                        }
                        else if (ev < 0)
                        {
                            curStreak = 0;
                        }
                    }
                }
                else
                {
                    if (battleTakedowns > 0)
                    {
                        curStreak += battleTakedowns;
                        if (curStreak > bestStreak)
                            bestStreak = curStreak;
                    }
                    if (rec.Downs > 0)
                        curStreak = 0;
                }
                data.StatBestStreak = bestStreak;
                data.StatCurStreak = curStreak;
                // 2. Расчёт прогресса очков внимания и характеристик
                if (hero.HeroDeveloper == null)
                {
                    JustPointsLogger.Warn($"Hero '{hero.Name}' ({hero.StringId}) has null HeroDeveloper!");
                    continue;
                }
                int directKills = rec.Kills;
                int battleKnockouts = rec.Knockouts;
                int convertedKillsFromKo = 0;
                if (directKills > 0)
                    data.Kills += directKills;
                if (settings.CountKnockouts && battleKnockouts > 0)
                {
                    int rate = Math.Max(1, settings.KnockoutsPerKill);
                    int totalKo = data.KO + battleKnockouts;
                    convertedKillsFromKo = totalKo / rate;
                    int remainKo = totalKo % rate;
                    data.KO = remainKo;
                    if (convertedKillsFromKo > 0)
                        data.Kills += convertedKillsFromKo;
                    JustPointsLogger.Info(
                    $"Knockouts for '{hero.Name}' ({hero.StringId}): +{battleKnockouts} KO -> +{convertedKillsFromKo} effective kill(s), remaining KO={remainKo}/{rate}.");
                }
                int effectiveKills = directKills + convertedKillsFromKo;
                if (effectiveKills <= 0) continue;
                bool isPlayer = mainHero != null && hero == mainHero;
                bool isCompanion = !isPlayer && hero.IsWanderer;
                bool isFamily = !isPlayer && !isCompanion;
                string role = isPlayer ? "Player" : (isCompanion ? "Companion" : "Family");
                JustPointsLogger.Info(
                $"Processing {(isRemoteClanBattle ? "remote clan " : "")}battle progress for '{hero.Name}' ({hero.StringId}) [Role={role}]: " +
                $"+{directKills} kills + {convertedKillsFromKo} from KO = +{effectiveKills} effective kills (Career kills={data.StatKills}, KO={data.StatKO}).");
                ProcessHeroAwards(hero, data, isPlayer, isFamily, isCompanion, effectiveKills, settings);
            }
            CleanupUnspendablePoints();
            JustPointsStorage.SaveData();
            LogClanHeroesSnapshot(isRemoteClanBattle ? "PostRemoteBattle" : "PostBattle");
            JustPointsLogger.BlankLine();
        }
        private static void ProcessHeroAwards(Hero hero, HeroCombatData data, bool isPlayer, bool isFamily, bool isCompanion,
        int kills, JustPointsSettings settings)
        {
            try
            {
                if (hero == null || data == null || kills <= 0) return;
                if (hero.HeroDeveloper == null) return;
                int awardedFocus = 0;
                int remainFocus = 0;
                int awardedAttr = 0;
                int remainAttr = 0;
                // ================== FOCUS POINTS ==================
                bool focusEnabled;
                int focusThreshold;
                if (isPlayer) { focusEnabled = settings.EnablePlayerFocus; focusThreshold = settings.PlayerKillsPerFocus; }
                else if (isFamily) { focusEnabled = settings.EnableFamilyFocus; focusThreshold = settings.FamilyKillsPerFocus; }
                else { focusEnabled = settings.EnableCompanionFocus; focusThreshold = settings.CompanionKillsPerFocus; }
                if (focusEnabled && focusThreshold > 0)
                {
                    if (!CanHeroSpendMoreFocus(hero))
                    {
                        if (data.FocusKills != 0)
                        {
                            JustPointsLogger.Info($"Hero '{hero.Name}' reached max focus cap; resetting focus kill progress.");
                            data.FocusKills = 0;
                        }
                    }
                    else
                    {
                        int prevFocusKills = data.FocusKills;
                        data.FocusKills += kills;
                        int totalFocusKills = data.FocusKills;
                        int desiredAward = totalFocusKills / focusThreshold;
                        if (desiredAward > 0)
                        {
                            int prevUnspent = hero.HeroDeveloper.UnspentFocusPoints;
                            hero.HeroDeveloper.UnspentFocusPoints += desiredAward;
                            data.BonusFocusAwarded += desiredAward;
                            int usedKills = desiredAward * focusThreshold;
                            remainFocus = totalFocusKills - usedKills;
                            awardedFocus = desiredAward;
                            data.FocusKills = remainFocus;
                            JustPointsLogger.Info(
                            $"AWARD FOCUS: '{hero.Name}' ({hero.StringId}) +{desiredAward} focus point(s). " +
                            $"Unspent: {prevUnspent} -> {hero.HeroDeveloper.UnspentFocusPoints}, KillsCalc: ({prevFocusKills}+{kills})={totalFocusKills}, Remaining={remainFocus}/{focusThreshold}.");
                        }
                        else
                        {
                            JustPointsLogger.Info($"Focus progress for '{hero.Name}': ({prevFocusKills}+{kills})={totalFocusKills}/{focusThreshold}.");
                        }
                    }
                }
                // ================== ATTRIBUTE POINTS ==================
                bool attEnabled;
                int attThreshold;
                if (isPlayer) { attEnabled = settings.EnablePlayerAttribute; attThreshold = settings.PlayerKillsPerAttribute; }
                else if (isFamily) { attEnabled = settings.EnableFamilyAttribute; attThreshold = settings.FamilyKillsPerAttribute; }
                else { attEnabled = settings.EnableCompanionAttribute; attThreshold = settings.CompanionKillsPerAttribute; }
                if (attEnabled && attThreshold > 0)
                {
                    if (!CanHeroSpendMoreAttributes(hero))
                    {
                        if (data.AttrKills != 0)
                        {
                            JustPointsLogger.Info($"Hero '{hero.Name}' reached max attribute cap; resetting attribute kill progress.");
                            data.AttrKills = 0;
                        }
                    }
                    else
                    {
                        int prevAttKills = data.AttrKills;
                        data.AttrKills += kills;
                        int totalAttKills = data.AttrKills;
                        int desiredAward = totalAttKills / attThreshold;
                        if (desiredAward > 0)
                        {
                            int prevUnspent = hero.HeroDeveloper.UnspentAttributePoints;
                            hero.HeroDeveloper.UnspentAttributePoints += desiredAward;
                            data.BonusAttrAwarded += desiredAward;
                            int usedKills = desiredAward * attThreshold;
                            remainAttr = totalAttKills - usedKills;
                            awardedAttr = desiredAward;
                            data.AttrKills = remainAttr;
                            JustPointsLogger.Info(
                            $"AWARD ATTR: '{hero.Name}' ({hero.StringId}) +{desiredAward} attribute point(s). " +
                            $"Unspent: {prevUnspent} -> {hero.HeroDeveloper.UnspentAttributePoints}, KillsCalc: ({prevAttKills}+{kills})={totalAttKills}, Remaining={remainAttr}/{attThreshold}.");
                        }
                        else
                        {
                            JustPointsLogger.Info($"Attribute progress for '{hero.Name}': ({prevAttKills}+{kills})={totalAttKills}/{attThreshold}.");
                        }
                    }
                }
                // Единое сводное уведомление в чат
                if (settings.ShowNotifications && Campaign.Current != null && (awardedFocus > 0 || awardedAttr > 0))
                {
                    try
                    {
                        TextObject msg;
                        if (awardedFocus > 0 && awardedAttr > 0)
                        {
                            msg = new TextObject("{=JP_BothGained}Just Points: {HERO} gained +{FOCUS} focus point(s) (rem: {REMAIN_F}) and +{ATTR} attribute point(s) (rem: {REMAIN_A}).");
                            msg.SetTextVariable("HERO", hero.Name);
                            msg.SetTextVariable("FOCUS", awardedFocus);
                            msg.SetTextVariable("REMAIN_F", remainFocus);
                            msg.SetTextVariable("ATTR", awardedAttr);
                            msg.SetTextVariable("REMAIN_A", remainAttr);
                        }
                        else if (awardedFocus > 0)
                        {
                            msg = new TextObject("{=JP_FocusGained}Just Points: {HERO} gained {POINTS} focus point(s). Remaining kills: {REMAIN}.");
                            msg.SetTextVariable("HERO", hero.Name);
                            msg.SetTextVariable("POINTS", awardedFocus);
                            msg.SetTextVariable("REMAIN", remainFocus);
                        }
                        else
                        {
                            msg = new TextObject("{=JP_AttributeGained}Just Points: {HERO} gained {POINTS} attribute point(s). Remaining kills: {REMAIN}.");
                            msg.SetTextVariable("HERO", hero.Name);
                            msg.SetTextVariable("POINTS", awardedAttr);
                            msg.SetTextVariable("REMAIN", remainAttr);
                        }
                        InformationManager.DisplayMessage(new InformationMessage(msg.ToString()));
                    }
                    catch (Exception ex)
                    {
                        JustPointsLogger.Error("DisplayMessage(Summary)", ex);
                    }
                }
                if (awardedFocus > 0 || awardedAttr > 0)
                {
                    JustPointsHerosPathIntegration.TryTriggerHerosPath(hero);
                }
            }
            catch (Exception ex)
            {
                JustPointsLogger.Error("ProcessHeroAwards", ex);
            }
        }
        public static void LogCurrentSettingsSnapshot(string context)
        {
            try
            {
                var s = JustPointsSettings.Instance;
                if (s == null)
                {
                    JustPointsLogger.Warn($"[{context}] JustPointsSettings.Instance is NULL!");
                    return;
                }
                JustPointsLogger.Info(
                $"[{context}] Settings: EnableMod={s.EnableMod}, HerosPath={s.EnableHerosPathIntegration}, Notify={s.ShowNotifications}, " +
                $"EncyclopediaStats={s.ShowCombatStatsInEncyclopedia}, SimBattles={s.CountSimulatedBattles}, ClanSimBattles={s.CountClanSimulatedBattles}, " +
                $"Knockouts={s.CountKnockouts}(1:{s.KnockoutsPerKill}), EnableLogging={s.EnableLogging} | " +
                $"Focus(P:{s.EnablePlayerFocus}/{s.PlayerKillsPerFocus}, F:{s.EnableFamilyFocus}/{s.FamilyKillsPerFocus}, C:{s.EnableCompanionFocus}/{s.CompanionKillsPerFocus}) | " +
                $"Attr(P:{s.EnablePlayerAttribute}/{s.PlayerKillsPerAttribute}, F:{s.EnableFamilyAttribute}/{s.FamilyKillsPerAttribute}, C:{s.EnableCompanionAttribute}/{s.CompanionKillsPerAttribute})");
            }
            catch (Exception ex)
            {
                JustPointsLogger.Error("LogCurrentSettingsSnapshot", ex);
            }
        }
        public static void LogClanHeroesSnapshot(string context)
        {
            try
            {
                Hero mainHero = Hero.MainHero;
                if (mainHero?.Clan == null)
                {
                    JustPointsLogger.Warn($"[{context}] MainHero or Clan is null.");
                    return;
                }
                var settings = JustPointsSettings.Instance;
                var details = new List<string>();

                foreach (var hero in mainHero.Clan.Heroes)
                {
                    if (hero == null) continue;
                    bool isPlayer = hero == mainHero;
                    bool isComp = !isPlayer && hero.IsWanderer;
                    string role = isPlayer ? "Player" : (isComp ? "Companion" : "Family");
                    string state = hero.HeroState.ToString();
                    string partyName = hero.PartyBelongedTo?.Name?.ToString() ?? "NoParty";
                    int unspentF = hero.HeroDeveloper?.UnspentFocusPoints ?? -1;
                    int unspentA = hero.HeroDeveloper?.UnspentAttributePoints ?? -1;
                    bool canF = CanHeroSpendMoreFocus(hero);
                    bool canA = CanHeroSpendMoreAttributes(hero);
                    var d = settings?.TryGetHeroData(hero);
                    int sKills = d?.StatKills ?? 0;
                    int sKo = d?.StatKO ?? 0;
                    int sBattles = d?.StatBattles ?? 0;
                    int sDowns = d?.StatDowns ?? 0;
                    int kFocus = d?.FocusKills ?? 0;
                    int kAttr = d?.AttrKills ?? 0;
                    details.Add(
                    $"  - {hero.Name} (Id={hero.StringId}, Role={role}, State={state}, Lvl={hero.Level}, Party='{partyName}', " +
                    $"UnspentF={unspentF}[CanSpend={canF}], UnspentA={unspentA}[CanSpend={canA}], Career:Kills={sKills}/KO={sKo}/Battles={sBattles}/Downs={sDowns}, Prog:F={kFocus}/A={kAttr})");
                }
                JustPointsLogger.Info($"[{context}] Clan '{mainHero.Clan.Name}' Heroes ({details.Count}):{Environment.NewLine}{string.Join(Environment.NewLine, details)}");
            }
            catch (Exception ex)
            {
                JustPointsLogger.Error($"LogClanHeroesSnapshot({context})", ex);
            }
        }
    }
}