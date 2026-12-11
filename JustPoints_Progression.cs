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

        public static void ProcessBattleTally(MapEvent mapEvent, Dictionary<Hero, int> killsDict, Dictionary<Hero, int> knockoutsDict, bool isRemoteClanBattle)
        {
            var settings = JustPointsSettings.Instance;
            if (settings == null || !settings.EnableMod)
                return;

            if (mapEvent == null || (killsDict.Count == 0 && knockoutsDict.Count == 0))
                return;

            if (isRemoteClanBattle)
            {
                JustPointsLogger.BlankLine();
                JustPointsLogger.Info(
                    $"Remote clan battle ended: EventType={mapEvent.EventType}, WinningSide={mapEvent.WinningSide}, " +
                    $"TrackedKillers={killsDict.Count}, TrackedKnockouters={knockoutsDict.Count}");
            }

            Hero mainHero;
            try { mainHero = Hero.MainHero; }
            catch { mainHero = null; }

            var battleHeroes = new HashSet<Hero>(killsDict.Keys);
            foreach (var h in knockoutsDict.Keys)
                battleHeroes.Add(h);

            foreach (Hero hero in battleHeroes)
            {
                if (hero == null) continue;
                if (hero.HeroState == Hero.CharacterStates.Dead)
                {
                    JustPointsLogger.Info($"Skipping dead hero '{hero.Name}' ({hero.StringId}).");
                    continue;
                }
                if (hero.HeroDeveloper == null)
                {
                    JustPointsLogger.Warn($"Hero '{hero.Name}' ({hero.StringId}) has null HeroDeveloper!");
                    continue;
                }

                int directKills = killsDict.TryGetValue(hero, out int k) ? k : 0;
                int battleKnockouts = knockoutsDict.TryGetValue(hero, out int ko) ? ko : 0;
                int convertedKillsFromKo = 0;

                if (directKills > 0)
                    settings.AddKillsForHero(hero, directKills);

                if (settings.CountKnockouts && battleKnockouts > 0)
                {
                    int rate = Math.Max(1, settings.KnockoutsPerKill);
                    int totalKo = settings.GetKnockoutsForHero(hero) + battleKnockouts;
                    convertedKillsFromKo = totalKo / rate;
                    int remainKo = totalKo % rate;
                    settings.SetKnockoutsForHero(hero, remainKo);
                    if (convertedKillsFromKo > 0)
                        settings.AddKillsForHero(hero, convertedKillsFromKo);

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
                    $"+{directKills} kills + {convertedKillsFromKo} from KO = +{effectiveKills} effective kills (Total career kills={settings.GetKillsForHero(hero)}).");

                ProcessHeroAwards(hero, isPlayer, isFamily, isCompanion, effectiveKills, settings);
            }

            CleanupUnspendablePoints();
            JustPointsStorage.SaveData();
            LogClanHeroesSnapshot(isRemoteClanBattle ? "PostRemoteBattle" : "PostBattle");
            JustPointsLogger.BlankLine();
        }

        private static void ProcessHeroAwards(Hero hero, bool isPlayer, bool isFamily, bool isCompanion,
            int kills, JustPointsSettings settings)
        {
            try
            {
                if (hero == null || kills <= 0) return;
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
                        if (settings.GetKillsForFocus(hero) != 0)
                        {
                            JustPointsLogger.Info($"Hero '{hero.Name}' reached max focus cap; resetting focus kill progress.");
                            settings.SetKillsForFocus(hero, 0);
                        }
                    }
                    else
                    {
                        int prevFocusKills = settings.GetKillsForFocus(hero);
                        settings.AddKillsForFocus(hero, kills);
                        int totalFocusKills = settings.GetKillsForFocus(hero);
                        int desiredAward = totalFocusKills / focusThreshold;
                        if (desiredAward > 0)
                        {
                            int prevUnspent = hero.HeroDeveloper.UnspentFocusPoints;
                            hero.HeroDeveloper.UnspentFocusPoints += desiredAward;
                            int usedKills = desiredAward * focusThreshold;
                            remainFocus = totalFocusKills - usedKills;
                            awardedFocus = desiredAward;
                            settings.SetKillsForFocus(hero, remainFocus);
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
                        if (settings.GetKillsForAttribute(hero) != 0)
                        {
                            JustPointsLogger.Info($"Hero '{hero.Name}' reached max attribute cap; resetting attribute kill progress.");
                            settings.SetKillsForAttribute(hero, 0);
                        }
                    }
                    else
                    {
                        int prevAttKills = settings.GetKillsForAttribute(hero);
                        settings.AddKillsForAttribute(hero, kills);
                        int totalAttKills = settings.GetKillsForAttribute(hero);
                        int desiredAward = totalAttKills / attThreshold;
                        if (desiredAward > 0)
                        {
                            int prevUnspent = hero.HeroDeveloper.UnspentAttributePoints;
                            hero.HeroDeveloper.UnspentAttributePoints += desiredAward;
                            int usedKills = desiredAward * attThreshold;
                            remainAttr = totalAttKills - usedKills;
                            awardedAttr = desiredAward;
                            settings.SetKillsForAttribute(hero, remainAttr);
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
                $"SimBattles={s.CountSimulatedBattles}, ClanSimBattles={s.CountClanSimulatedBattles}, Knockouts={s.CountKnockouts}(1:{s.KnockoutsPerKill}), EnableLogging={s.EnableLogging} | " +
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
                    int kTotal = settings?.GetKillsForHero(hero) ?? 0;
                    int koTotal = settings?.GetKnockoutsForHero(hero) ?? 0;
                    int kFocus = settings?.GetKillsForFocus(hero) ?? 0;
                    int kAttr = settings?.GetKillsForAttribute(hero) ?? 0;
                    details.Add(
                    $"  - {hero.Name} (Id={hero.StringId}, Role={role}, State={state}, Lvl={hero.Level}, Party='{partyName}', " +
                    $"UnspentF={unspentF}[CanSpend={canF}], UnspentA={unspentA}[CanSpend={canA}], Saved:Kills={kTotal}/KO={koTotal}/F={kFocus}/A={kAttr})");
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