using MCM.Abstractions.Base.Global;
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.CharacterDevelopment;
using TaleWorlds.CampaignSystem.Extensions;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.ModuleManager;
using TaleWorlds.MountAndBlade;
using Path = System.IO.Path;

namespace JustPoints
{
    public class JustPointsSubModule : MBSubModuleBase
    {
        public static JustPointsSubModule Current { get; private set; }

        private readonly Dictionary<Hero, int> _killsInCurrentBattle = new Dictionary<Hero, int>();
        private readonly HashSet<string> _loggedFirstKillHeroesInBattle = new HashSet<string>();

        private bool _isInRealBattle = false;
        private bool _isGameFullyLoaded = false;
        private bool _fallbackDetectorUsedInBattle = false;

        // Счетчики диагностики боя
        private int _statTotalDeaths = 0;
        private int _statNoBattle = 0;
        private int _statNotHuman = 0;
        private int _statNotEnemy = 0;
        private int _statNoHero = 0;
        private int _statOtherClan = 0;
        private int _statDeadKiller = 0;

        // Одна папка на карьеру: Configs\JustPoints\<sanitized-id>\data.txt
        private const string DataFileName = "data.txt";
        private const string LegacySaveFileName = "JustPointsData.txt";
        private const string FileMarker = "#JustPoints v1.0";
        private const string CampaignIdPrefix = "CampaignId|";

        private string DataFolder
        {
            get
            {
                string dir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                    "Mount and Blade II Bannerlord", "Configs", "JustPoints");
                if (!Directory.Exists(dir))
                    Directory.CreateDirectory(dir);
                return dir;
            }
        }

        // =====================================================================
        // ПУТИ
        // =====================================================================

        private string GetCampaignFolder(string campaignId)
        {
            if (string.IsNullOrEmpty(campaignId)) return null;
            string safeId = SanitizeFolderName(campaignId);
            if (string.IsNullOrEmpty(safeId)) return null;
            return Path.Combine(DataFolder, safeId);
        }

        private string GetDataFilePath(string campaignId)
        {
            string folder = GetCampaignFolder(campaignId);
            return folder == null ? null : Path.Combine(folder, DataFileName);
        }

        private static string SanitizeFolderName(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            char[] invalid = Path.GetInvalidFileNameChars();
            char[] chars = name.ToCharArray();
            for (int i = 0; i < chars.Length; i++)
            {
                char c = chars[i];
                if (Array.IndexOf(invalid, c) >= 0 || c == '|' || c == '\\' || c == '/')
                    chars[i] = '_';
            }
            return new string(chars);
        }

        // =====================================================================
        // МИГРАЦИЯ ИЗ СТАРЫХ РАСКЛАДОК
        // =====================================================================

        private void MigrateLegacyIfAny(string campaignId, string newPath)
        {
            try
            {
                if (File.Exists(newPath)) return;

                string folder = GetCampaignFolder(campaignId);
                if (folder == null) return;

                string flatPath = Path.Combine(DataFolder, SanitizeFolderName(campaignId) + ".txt");
                if (TryCopyLegacyWithMatchingId(flatPath, campaignId, newPath))
                {
                    JustPointsLogger.Info($"Migrated legacy flat file '{flatPath}' -> '{newPath}'.");
                    try { File.Delete(flatPath); } catch { }
                    return;
                }

                string legacyPath = Path.Combine(DataFolder, LegacySaveFileName);
                if (TryCopyLegacyWithMatchingId(legacyPath, campaignId, newPath))
                {
                    JustPointsLogger.Info($"Migrated legacy unified file '{legacyPath}' -> '{newPath}'.");
                }
            }
            catch (Exception ex) { LogError("MigrateLegacyIfAny", ex); }
        }

        private bool TryCopyLegacyWithMatchingId(string legacyPath, string campaignId, string newPath)
        {
            try
            {
                if (string.IsNullOrEmpty(legacyPath) || !File.Exists(legacyPath)) return false;

                string[] lines = File.ReadAllLines(legacyPath);
                if (lines.Length < 2) return false;
                if (!string.Equals(lines[0].Trim(), FileMarker, StringComparison.Ordinal)) return false;
                if (!lines[1].StartsWith(CampaignIdPrefix, StringComparison.Ordinal)) return false;

                string storedId = lines[1].Substring(CampaignIdPrefix.Length);
                if (!string.Equals(storedId, campaignId, StringComparison.Ordinal)) return false;

                string dir = Path.GetDirectoryName(newPath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    Directory.CreateDirectory(dir);

                AtomicWriteAllLines(newPath, lines);
                return true;
            }
            catch (Exception ex) { LogError("TryCopyLegacyWithMatchingId", ex); return false; }
        }

        // =====================================================================
        // ЖИЗНЕННЫЙ ЦИКЛ
        // =====================================================================

        protected override void OnSubModuleLoad()
        {
            base.OnSubModuleLoad();
            Current = this;

            try
            {
                string modVer = Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? "unknown";
                string appVer = ApplicationVersion.FromParametersFile().ToString();
                string runtimeVer = Environment.Version?.ToString() ?? "unknown";

                JustPointsLogger.Info($"=== SubModule Loaded | ModVer={modVer} | AppVer={appVer} | Runtime={runtimeVer} ===");
                JustPointsLogger.Info($"DataFolder='{DataFolder}' | LogsFolder='{JustPointsLogger.LogsFolder}'");
                LogActiveModules();
            }
            catch (Exception ex) { LogError("OnSubModuleLoad", ex); }
        }

        private void LogActiveModules()
        {
            try
            {
                var modules = ModuleHelper.GetModules();
                if (modules == null || modules.Count == 0)
                {
                    JustPointsLogger.Warn("Active Modules list is empty or null.");
                    return;
                }

                var list = new List<string>();
                foreach (var mod in modules)
                {
                    if (mod != null && mod.IsSelected)
                    {
                        list.Add($"{mod.Id}({mod.Version})");
                    }
                }
                JustPointsLogger.Info($"Active Modules ({list.Count}): {string.Join(", ", list)}");
            }
            catch (Exception ex) { LogError("LogActiveModules", ex); }
        }

        protected override void OnGameStart(Game game, IGameStarter gameStarterObject)
        {
            base.OnGameStart(game, gameStarterObject);

            try
            {
                JustPointsLogger.Info($"OnGameStart called. GameType={game?.GameType?.GetType().Name ?? "null"}");

                if (!(game.GameType is Campaign))
                {
                    JustPointsLogger.Info("GameType is not Campaign (e.g. Custom Battle), skipping campaign hooks.");
                    return;
                }

                CampaignEvents.MapEventStarted.AddNonSerializedListener(this, OnMapEventStarted);
                CampaignEvents.MapEventEnded.AddNonSerializedListener(this, OnMapEventEnded);
                CampaignEvents.OnNewGameCreatedEvent.AddNonSerializedListener(this, OnNewGameCreated);
                CampaignEvents.OnGameLoadedEvent.AddNonSerializedListener(this, OnGameLoaded);

                JustPointsLogger.Info("Campaign event listeners registered successfully.");
            }
            catch (Exception ex) { LogError("OnGameStart", ex); }
        }

        public override void OnGameEnd(Game game)
        {
            JustPointsLogger.Info("OnGameEnd called.");
            try { SaveData(); } catch (Exception ex) { LogError("SaveData (OnGameEnd)", ex); }
            _isGameFullyLoaded = false;
            _isInRealBattle = false;
            _killsInCurrentBattle.Clear();
            _loggedFirstKillHeroesInBattle.Clear();
            try { base.OnGameEnd(game); } catch (Exception ex) { LogError("base.OnGameEnd", ex); }
        }

        public override void OnMissionBehaviorInitialize(Mission mission)
        {
            try
            {
                base.OnMissionBehaviorInitialize(mission);
                if (mission == null) return;

                if (mission.GetMissionBehavior<JustPointsMissionBehavior>() == null)
                {
                    mission.AddMissionBehavior(new JustPointsMissionBehavior(this));
                    string playerMapEventType = MapEvent.PlayerMapEvent?.EventType.ToString() ?? "null";
                    JustPointsLogger.Info($"Mission init: Scene='{mission.SceneName ?? "unknown"}', CombatType={mission.CombatType}, IsInRealBattle={_isInRealBattle}, PlayerMapEvent={playerMapEventType}");
                }
            }
            catch (Exception ex) { LogError("OnMissionBehaviorInitialize", ex); }
        }
        private void LogCurrentSettingsSnapshot(string context)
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
                $"[{context}] Settings: EnableMod={s.EnableMod}, EnableLogging={s.EnableLogging} | " +
                $"Focus(P:{s.EnablePlayerFocus}/{s.PlayerKillsPerFocus}, F:{s.EnableFamilyFocus}/{s.FamilyKillsPerFocus}, C:{s.EnableCompanionFocus}/{s.CompanionKillsPerFocus}) | " +
                $"Attr(P:{s.EnablePlayerAttribute}/{s.PlayerKillsPerAttribute}, F:{s.EnableFamilyAttribute}/{s.FamilyKillsPerAttribute}, C:{s.EnableCompanionAttribute}/{s.CompanionKillsPerAttribute})");
            }
            catch (Exception ex) { LogError("LogCurrentSettingsSnapshot", ex); }
        }
        private void LogClanHeroesSnapshot(string context)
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
                    int kFocus = settings?.GetKillsForFocus(hero) ?? 0;
                    int kAttr = settings?.GetKillsForAttribute(hero) ?? 0;
                    details.Add(
                    $"  - {hero.Name} (Id={hero.StringId}, Role={role}, State={state}, Lvl={hero.Level}, Party='{partyName}', " +
                    $"UnspentF={unspentF}[CanSpend={canF}], UnspentA={unspentA}[CanSpend={canA}], SavedKills:Total={kTotal}/F={kFocus}/A={kAttr})");
                }
                JustPointsLogger.Info($"[{context}] Clan '{mainHero.Clan.Name}' Heroes ({details.Count}):{Environment.NewLine}{string.Join(Environment.NewLine, details)}");
            }
            catch (Exception ex) { LogError($"LogClanHeroesSnapshot({context})", ex); }
        }
        // =====================================================================
        // ФЛАГ «НАСТОЯЩИЙ БОЙ» И ТЕЛЕМЕТРИЯ БИТВЫ
        // =====================================================================
        private void ResetBattleStats()
        {
            _killsInCurrentBattle.Clear();
            _loggedFirstKillHeroesInBattle.Clear();
            _fallbackDetectorUsedInBattle = false;
            _statTotalDeaths = 0;
            _statNoBattle = 0;
            _statNotHuman = 0;
            _statNotEnemy = 0;
            _statNoHero = 0;
            _statOtherClan = 0;
            _statDeadKiller = 0;
        }
        private void OnMapEventStarted(MapEvent mapEvent, PartyBase attackerParty, PartyBase defenderParty)
        {
            try
            {
                if (mapEvent == null) return;
                var mainParty = MobileParty.MainParty?.Party;
                if (mainParty == null) return;
                if (mapEvent.InvolvedParties.Contains(mainParty) || mapEvent.IsPlayerMapEvent)
                {
                    _isInRealBattle = true;
                    ResetBattleStats();
                    string involved = string.Join(", ", mapEvent.InvolvedParties.Select(p => $"{p?.Name}(Side={p?.Side})"));
                    JustPointsLogger.Info(
                    $"Battle started: EventType={mapEvent.EventType}, IsPlayerMapEvent={mapEvent.IsPlayerMapEvent}, " +
                    $"IsHideout={mapEvent.EventType == MapEvent.BattleTypes.Hideout}, Pos={mapEvent.Position}, " +
                    $"Attacker='{attackerParty?.Name}', Defender='{defenderParty?.Name}', Involved=[{involved}]");
                }
            }
            catch (Exception ex) { LogError("OnMapEventStarted", ex); }
        }
        private void OnMapEventEnded(MapEvent mapEvent)
        {
            try
            {
                bool wasInBattle = _isInRealBattle;
                _isInRealBattle = false;
                if (!wasInBattle && _killsInCurrentBattle.Count == 0 && _statTotalDeaths == 0)
                    return;
                JustPointsLogger.Info(
                $"Battle ended: EventType={mapEvent?.EventType.ToString() ?? "null"}, WinningSide={mapEvent?.WinningSide.ToString() ?? "null"}, " +
                $"TrackedKillers={_killsInCurrentBattle.Count}, FallbackUsed={_fallbackDetectorUsedInBattle} | " +
                $"MissionStats(Deaths={_statTotalDeaths}, NoBattle={_statNoBattle}, NotHuman={_statNotHuman}, NotEnemy={_statNotEnemy}, NoHero={_statNoHero}, OtherClan={_statOtherClan}, DeadKiller={_statDeadKiller})");
                var settings = JustPointsSettings.Instance;
                if (settings == null || !settings.EnableMod)
                {
                    JustPointsLogger.Info($"Battle results ignored: settings={(settings == null ? "null" : "EnableMod=false")}.");
                    ResetBattleStats();
                    return;
                }
                if (mapEvent == null || _killsInCurrentBattle.Count == 0)
                {
                    ResetBattleStats();
                    return;
                }
                Hero mainHero;
                try { mainHero = Hero.MainHero; }
                catch { mainHero = null; }
                foreach (var kvp in _killsInCurrentBattle)
                {
                    if (kvp.Key == null) continue;
                    if (kvp.Key.HeroState == Hero.CharacterStates.Dead)
                    {
                        JustPointsLogger.Info($"Skipping dead hero '{kvp.Key.Name}' ({kvp.Key.StringId}) with {kvp.Value} battle kills.");
                        continue;
                    }
                    if (kvp.Value <= 0) continue;
                    settings.AddKillsForHero(kvp.Key, kvp.Value);
                }
                foreach (var kvp in _killsInCurrentBattle)
                {
                    Hero hero = kvp.Key;
                    if (hero == null) continue;
                    if (hero.HeroState == Hero.CharacterStates.Dead) continue;
                    if (hero.HeroDeveloper == null)
                    {
                        JustPointsLogger.Warn($"Hero '{hero.Name}' ({hero.StringId}) has null HeroDeveloper!");
                        continue;
                    }
                    bool isPlayer = mainHero != null && hero == mainHero;
                    bool isCompanion = !isPlayer && hero.IsWanderer;
                    bool isFamily = !isPlayer && !isCompanion;
                    string role = isPlayer ? "Player" : (isCompanion ? "Companion" : "Family");
                    JustPointsLogger.Info($"Processing battle kills for '{hero.Name}' ({hero.StringId}) [Role={role}, IsWanderer={hero.IsWanderer}]: +{kvp.Value} kills (Total career kills={settings.GetKillsForHero(hero)}).");
                    ProcessHeroAwards(hero, isPlayer, isFamily, isCompanion, kvp.Value, settings);
                }
                ResetBattleStats();
                CleanupUnspendablePoints();
                SaveData();
                LogClanHeroesSnapshot("PostBattle");
            }
            catch (Exception ex) { LogError("OnMapEventEnded", ex); }
        }
        public void OnAgentRemovedInternal(Agent affectedAgent, Agent affectorAgent, AgentState agentState, KillingBlow killingBlow)
        {
            try
            {
                if (agentState != AgentState.Killed) return;
                _statTotalDeaths++;
                bool inBattle = _isInRealBattle;
                if (!inBattle && MapEvent.PlayerMapEvent != null)
                {
                    inBattle = true;
                    _fallbackDetectorUsedInBattle = true;
                }
                if (!inBattle)
                {
                    _statNoBattle++;
                    return;
                }
                if (affectedAgent == null || affectorAgent == null) return;
                if (!affectedAgent.IsHuman || !affectorAgent.IsHuman)
                {
                    _statNotHuman++;
                    return;
                }
                if (affectedAgent.Team == null || affectorAgent.Team == null || !affectorAgent.Team.IsEnemyOf(affectedAgent.Team))
                {
                    _statNotEnemy++;
                    return;
                }
                CharacterObject killerChar = affectorAgent.Character as CharacterObject;
                if (killerChar == null || killerChar.HeroObject == null)
                {
                    _statNoHero++;
                    return;
                }
                Hero killerHero = killerChar.HeroObject;
                if (!IsClanHeroForCounting(killerHero))
                {
                    if (killerHero.HeroState == Hero.CharacterStates.Dead)
                        _statDeadKiller++;
                    else
                        _statOtherClan++;
                    return;
                }
                if (_killsInCurrentBattle.ContainsKey(killerHero))
                    _killsInCurrentBattle[killerHero]++;
                else
                    _killsInCurrentBattle[killerHero] = 1;
                if (!_loggedFirstKillHeroesInBattle.Contains(killerHero.StringId))
                {
                    _loggedFirstKillHeroesInBattle.Add(killerHero.StringId);
                    string victimName = affectedAgent.Character?.Name?.ToString() ?? "Unknown";
                    string weaponClass = killingBlow.WeaponClass.ToString();
                    JustPointsLogger.Info(
                    $"First kill in battle by '{killerHero.Name}' ({killerHero.StringId}): victim='{victimName}', " +
                    $"WeaponClass={weaponClass}, DamageType={killingBlow.DamageType}, FallbackDetector={_fallbackDetectorUsedInBattle}");
                }
            }
            catch (Exception ex) { LogError("OnAgentRemovedInternal", ex); }
        }
        private bool IsClanHeroForCounting(Hero hero)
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
        // =====================================================================
        // ПРОВЕРКА: ЕСТЬ ЛИ КУДА ТРАТИТЬ ОЧКИ
        // =====================================================================
        private static bool CanHeroSpendMoreFocus(Hero hero)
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
        private static bool CanHeroSpendMoreAttributes(Hero hero)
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
        private void CleanupUnspendablePoints()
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
            catch (Exception ex) { LogError("CleanupUnspendablePoints", ex); }
        }
        // =====================================================================
        // НАЧИСЛЕНИЕ ОЧКОВ
        // =====================================================================
        private void ProcessHeroAwards(Hero hero, bool isPlayer, bool isFamily, bool isCompanion,
        int kills, JustPointsSettings settings)
        {
            try
            {
                if (hero == null || kills <= 0) return;
                if (hero.HeroDeveloper == null) return;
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
                            int remaining = totalFocusKills - usedKills;
                            settings.SetKillsForFocus(hero, remaining);
                            JustPointsLogger.Info(
                            $"AWARD FOCUS: '{hero.Name}' ({hero.StringId}) +{desiredAward} focus point(s). " +
                            $"Unspent: {prevUnspent} -> {hero.HeroDeveloper.UnspentFocusPoints}, KillsCalc: ({prevFocusKills}+{kills})={totalFocusKills}, Remaining={remaining}/{focusThreshold}.");
                            try
                            {
                                TextObject msg = new TextObject("{=JP_FocusGained}Just Points: {HERO} gained {POINTS} focus point(s). Remaining kills: {REMAIN}.");
                                msg.SetTextVariable("HERO", hero.Name);
                                msg.SetTextVariable("POINTS", desiredAward);
                                msg.SetTextVariable("REMAIN", remaining);
                                if (Campaign.Current != null)
                                    InformationManager.DisplayMessage(new InformationMessage(msg.ToString()));
                            }
                            catch (Exception ex) { LogError("DisplayMessage(Focus)", ex); }
                        }
                        else
                        {
                            JustPointsLogger.Info($"Focus progress for '{hero.Name}': ({prevFocusKills}+{kills})={totalFocusKills}/{focusThreshold}.");
                        }
                    }
                }
                else
                {
                    JustPointsLogger.Info($"Focus disabled or threshold<=0 for '{hero.Name}' (Enabled={focusEnabled}, Threshold={focusThreshold}).");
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
                            int remaining = totalAttKills - usedKills;
                            settings.SetKillsForAttribute(hero, remaining);
                            JustPointsLogger.Info(
                            $"AWARD ATTR: '{hero.Name}' ({hero.StringId}) +{desiredAward} attribute point(s). " +
                            $"Unspent: {prevUnspent} -> {hero.HeroDeveloper.UnspentAttributePoints}, KillsCalc: ({prevAttKills}+{kills})={totalAttKills}, Remaining={remaining}/{attThreshold}.");
                            try
                            {
                                TextObject msg = new TextObject("{=JP_AttributeGained}Just Points: {HERO} gained {POINTS} attribute point(s). Remaining kills: {REMAIN}.");
                                msg.SetTextVariable("HERO", hero.Name);
                                msg.SetTextVariable("POINTS", desiredAward);
                                msg.SetTextVariable("REMAIN", remaining);
                                if (Campaign.Current != null)
                                    InformationManager.DisplayMessage(new InformationMessage(msg.ToString()));
                            }
                            catch (Exception ex) { LogError("DisplayMessage(Attribute)", ex); }
                        }
                        else
                        {
                            JustPointsLogger.Info($"Attribute progress for '{hero.Name}': ({prevAttKills}+{kills})={totalAttKills}/{attThreshold}.");
                        }
                    }
                }
                else
                {
                    JustPointsLogger.Info($"Attribute disabled or threshold<=0 for '{hero.Name}' (Enabled={attEnabled}, Threshold={attThreshold}).");
                }
            }
            catch (Exception ex) { LogError("ProcessHeroAwards", ex); }
        }
        // =====================================================================
        // СОБЫТИЯ КАМПАНИИ
        // =====================================================================
        private void OnNewGameCreated(CampaignGameStarter starter)
        {
            try
            {
                string id = Campaign.Current?.UniqueGameId ?? "null";
                JustPointsLogger.Info($"OnNewGameCreated fired. CampaignId='{id}'");
                _isGameFullyLoaded = true;
                LogCurrentSettingsSnapshot("OnNewGameCreated");
                LoadData();
                CleanupStaleHeroes();
                CleanupUnspendablePoints();
                LogClanHeroesSnapshot("OnNewGameCreated");
            }
            catch (Exception ex) { LogError("OnNewGameCreated", ex); }
        }
        private void OnGameLoaded(CampaignGameStarter starter)
        {
            try
            {
                string id = Campaign.Current?.UniqueGameId ?? "null";
                JustPointsLogger.Info($"OnGameLoaded fired. CampaignId='{id}'");
                _isGameFullyLoaded = true;
                LogCurrentSettingsSnapshot("OnGameLoaded");
                LoadData();
                CleanupStaleHeroes();
                CleanupUnspendablePoints();
                LogClanHeroesSnapshot("OnGameLoaded");
            }
            catch (Exception ex) { LogError("OnGameLoaded", ex); }
        }
        // =====================================================================
        // СПИСОК ЧЛЕНОВ КЛАНА
        // =====================================================================
        private List<string> GetCurrentClanMemberIds()
        {
            var result = new List<string>();
            try
            {
                if (!_isGameFullyLoaded || Campaign.Current == null) return result;
                Hero mainHero;
                try { mainHero = Hero.MainHero; }
                catch { return result; }
                if (mainHero == null || mainHero.Clan == null) return result;
                foreach (var hero in mainHero.Clan.Heroes)
                {
                    if (hero != null && hero.HeroState != Hero.CharacterStates.Dead
                    && !string.IsNullOrEmpty(hero.StringId))
                        result.Add(hero.StringId);
                }
            }
            catch (Exception ex) { LogError("GetCurrentClanMemberIds", ex); }
            return result;
        }
        // =====================================================================
        // СОХРАНЕНИЕ / ЗАГРУЗКА
        // =====================================================================
        private void LoadData()
        {
            try
            {
                var settings = JustPointsSettings.Instance;
                if (settings == null)
                {
                    JustPointsLogger.Warn("LoadData aborted: JustPointsSettings.Instance is null.");
                    return;
                }
                settings.AccumulatedKills.Clear();
                settings.AccumulatedKillsForFocus.Clear();
                settings.AccumulatedKillsForAttribute.Clear();
                if (Campaign.Current == null)
                {
                    JustPointsLogger.Warn("LoadData aborted: Campaign.Current is null.");
                    return;
                }
                string currentCampaignId = Campaign.Current.UniqueGameId;
                if (string.IsNullOrEmpty(currentCampaignId))
                {
                    JustPointsLogger.Warn("LoadData aborted: Campaign.UniqueGameId is empty.");
                    return;
                }
                string filePath = GetDataFilePath(currentCampaignId);
                if (string.IsNullOrEmpty(filePath)) return;
                if (!File.Exists(filePath))
                    MigrateLegacyIfAny(currentCampaignId, filePath);
                if (!File.Exists(filePath))
                {
                    JustPointsLogger.Info($"LoadData: No existing data file at '{filePath}' (new campaign or first run).");
                    return;
                }
                string[] lines = File.ReadAllLines(filePath);
                if (lines.Length < 1) return;
                if (!string.Equals(lines[0].Trim(), FileMarker, StringComparison.Ordinal))
                {
                    JustPointsLogger.Warn($"LoadData: Invalid file marker '{lines[0]}' in '{filePath}'.");
                    return;
                }
                int dataStart = 1;
                if (lines.Length >= 2 && lines[1].StartsWith(CampaignIdPrefix, StringComparison.Ordinal))
                {
                    string storedId = lines[1].Substring(CampaignIdPrefix.Length);
                    if (!string.Equals(storedId, currentCampaignId, StringComparison.Ordinal))
                    {
                        JustPointsLogger.Warn($"LoadData: CampaignId mismatch in '{filePath}' (expected '{currentCampaignId}', found '{storedId}').");
                        return;
                    }
                    dataStart = 2;
                }
                for (int i = dataStart; i < lines.Length; i++)
                {
                    string line = lines[i];
                    if (string.IsNullOrWhiteSpace(line)) continue;
                    string[] parts = line.Split('|');
                    if (parts.Length < 3) continue;
                    string type = parts[0];
                    string heroId = parts[1];
                    string value = parts[2];
                    if (string.IsNullOrEmpty(heroId)) continue;
                    switch (type)
                    {
                        case "Kills":
                            if (int.TryParse(value, out int kills))
                                settings.AccumulatedKills[heroId] = kills;
                            break;
                        case "Focus":
                            if (int.TryParse(value, out int fk))
                                settings.AccumulatedKillsForFocus[heroId] = fk;
                            break;
                        case "Attr":
                            if (int.TryParse(value, out int ak))
                                settings.AccumulatedKillsForAttribute[heroId] = ak;
                            break;
                    }
                }
                JustPointsLogger.Info(
                $"LoadData completed from '{filePath}': " +
                $"Kills=[{FormatDict(settings.AccumulatedKills)}], " +
                $"Focus=[{FormatDict(settings.AccumulatedKillsForFocus)}], " +
                $"Attr=[{FormatDict(settings.AccumulatedKillsForAttribute)}]");
            }
            catch (Exception ex) { LogError("LoadData", ex); }
        }
        private void SaveData()
        {
            try
            {
                var settings = JustPointsSettings.Instance;
                if (settings == null || Campaign.Current == null) return;
                string currentCampaignId = Campaign.Current.UniqueGameId;
                if (string.IsNullOrEmpty(currentCampaignId)) return;
                string filePath = GetDataFilePath(currentCampaignId);
                if (string.IsNullOrEmpty(filePath)) return;
                string dir = Path.GetDirectoryName(filePath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    Directory.CreateDirectory(dir);
                var lines = new List<string>
{
FileMarker,
CampaignIdPrefix + currentCampaignId
};
                foreach (var kvp in settings.AccumulatedKills)
                    if (!string.IsNullOrEmpty(kvp.Key))
                        lines.Add($"Kills|{kvp.Key}|{kvp.Value}");
                foreach (var kvp in settings.AccumulatedKillsForFocus)
                    if (!string.IsNullOrEmpty(kvp.Key))
                        lines.Add($"Focus|{kvp.Key}|{kvp.Value}");
                foreach (var kvp in settings.AccumulatedKillsForAttribute)
                    if (!string.IsNullOrEmpty(kvp.Key))
                        lines.Add($"Attr|{kvp.Key}|{kvp.Value}");
                AtomicWriteAllLines(filePath, lines);
                JustPointsLogger.Info(
                $"SaveData completed to '{filePath}': " +
                $"Kills=[{FormatDict(settings.AccumulatedKills)}], " +
                $"Focus=[{FormatDict(settings.AccumulatedKillsForFocus)}], " +
                $"Attr=[{FormatDict(settings.AccumulatedKillsForAttribute)}]");
            }
            catch (Exception ex) { LogError("SaveData", ex); }
        }
        private static string FormatDict(Dictionary<string, int> dict)
        {
            if (dict == null || dict.Count == 0) return "empty";
            return string.Join(", ", dict.Select(kvp => $"{kvp.Key}:{kvp.Value}"));
        }
        private static void AtomicWriteAllLines(string path, IEnumerable<string> lines)
        {
            try
            {
                string tmp = path + ".tmp";
                File.WriteAllLines(tmp, lines);
                if (File.Exists(path)) File.Delete(path);
                File.Move(tmp, path);
            }
            catch (Exception ex)
            {
                JustPointsLogger.Error($"AtomicWriteAllLines({path})", ex);
            }
        }
        private void CleanupStaleHeroes()
        {
            try
            {
                var settings = JustPointsSettings.Instance;
                if (settings == null) return;
                var currentIds = GetCurrentClanMemberIds();
                if (currentIds.Count == 0) return;
                var staleKills = settings.AccumulatedKills.Keys
                .Where(id => !currentIds.Contains(id)).ToList();
                foreach (var id in staleKills) settings.AccumulatedKills.Remove(id);
                var staleFocus = settings.AccumulatedKillsForFocus.Keys
                .Where(id => !currentIds.Contains(id)).ToList();
                foreach (var id in staleFocus) settings.AccumulatedKillsForFocus.Remove(id);
                var staleAttr = settings.AccumulatedKillsForAttribute.Keys
                .Where(id => !currentIds.Contains(id)).ToList();
                foreach (var id in staleAttr) settings.AccumulatedKillsForAttribute.Remove(id);
                int totalRemoved = staleKills.Count + staleFocus.Count + staleAttr.Count;
                if (totalRemoved > 0)
                {
                    JustPointsLogger.Info($"CleanupStaleHeroes removed {totalRemoved} stale entries (Kills:[{string.Join(",", staleKills)}], Focus:[{string.Join(",", staleFocus)}], Attr:[{string.Join(",", staleAttr)}]).");
                    SaveData();
                }
            }
            catch (Exception ex) { LogError("CleanupStaleHeroes", ex); }
        }
        private void LogError(string context, Exception ex)
        {
            JustPointsLogger.Error(context, ex);
        }
    }
    // =========================================================================
    // MISSION BEHAVIOR — только для счётчика убийств
    // =========================================================================
    public class JustPointsMissionBehavior : MissionBehavior
    {
        private readonly JustPointsSubModule _subModule;
        public JustPointsMissionBehavior(JustPointsSubModule subModule)
        {
            _subModule = subModule;
        }
        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;
        public override void OnAgentRemoved(Agent affectedAgent, Agent affectorAgent,
        AgentState agentState, KillingBlow killingBlow)
        {
            try
            {
                base.OnAgentRemoved(affectedAgent, affectorAgent, agentState, killingBlow);
                _subModule?.OnAgentRemovedInternal(affectedAgent, affectorAgent, agentState, killingBlow);
            }
            catch (Exception ex)
            {
                JustPointsLogger.Error("JustPointsMissionBehavior.OnAgentRemoved", ex);
            }
        }
    }
}