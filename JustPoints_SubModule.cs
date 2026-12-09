using HarmonyLib;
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
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.ModuleManager;
using TaleWorlds.MountAndBlade;
using Path = System.IO.Path;

namespace JustPoints
{

    public class JustPointsSubModule : MBSubModuleBase
    {
        private class BattleTally
        {
            public readonly Dictionary<Hero, int> Kills = new Dictionary<Hero, int>();
            public readonly Dictionary<Hero, int> Knockouts = new Dictionary<Hero, int>();
        }

        private readonly Dictionary<MapEvent, BattleTally> _remoteClanBattles = new Dictionary<MapEvent, BattleTally>();



        public static JustPointsSubModule Current { get; private set; }

        private Harmony _harmony;

        private readonly Dictionary<Hero, int> _killsInCurrentBattle = new Dictionary<Hero, int>();
        private readonly Dictionary<Hero, int> _knockoutsInCurrentBattle = new Dictionary<Hero, int>();
        private readonly HashSet<string> _loggedFirstKillHeroesInBattle = new HashSet<string>();

        private bool _isInRealBattle = false;
        private bool _isGameFullyLoaded = false;
        private bool _fallbackDetectorUsedInBattle = false;

        // Счетчики диагностики боя
        private int _statTotalDeaths = 0;
        private int _statTotalUnconscious = 0;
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

        // Кэш Reflection для интеграции с Hero's Path
        private static bool _herosPathChecked = false;
        private static PropertyInfo _hpTemplateStoreInstanceProp;
        private static PropertyInfo _hpTemplateListProp;
        private static MethodInfo _hpFindHeroTemplateMethod;
        private static ConstructorInfo _hpHeroTargetCtor;
        private static MethodInfo _hpCatchUpMethod;

        private void PruneFinalizedRemoteBattles()
        {
            if (_remoteClanBattles.Count == 0) return;

            var staleEvents = _remoteClanBattles.Keys
                .Where(e => e == null || e.IsFinalized)
                .ToList();

            foreach (var e in staleEvents)
                _remoteClanBattles.Remove(e);
        }

        public void OnSimulatedHitInternal(MapEvent mapEvent, CharacterObject strikerTroop, CharacterObject struckTroop, int damage, bool isKnockout)
        {
            try
            {
                var settings = JustPointsSettings.Instance;
                if (settings == null || !settings.EnableMod) return;
                if (strikerTroop == null || struckTroop == null) return;

                Hero killerHero = strikerTroop.HeroObject;
                if (killerHero == null || !IsClanHeroForCounting(killerHero)) return;

                var mainParty = MobileParty.MainParty?.Party;
                bool isPlayerMapEvent = mapEvent != null &&
                    (mapEvent.IsPlayerMapEvent || (mainParty != null && mapEvent.InvolvedParties.Contains(mainParty)));

                // Вариант 1: Автобой с участием главного отряда игрока
                if (isPlayerMapEvent)
                {
                    if (Mission.Current != null) return;
                    if (!settings.CountSimulatedBattles) return;
                    if (!_isInRealBattle) return;

                    JustPointsLogger.Info(
                        $"Simulated finishing strike (Player Party): Hero='{killerHero.Name}' ({killerHero.StringId}), " +
                        $"Victim='{struckTroop.Name}', Damage={damage}, IsKnockout={isKnockout}");

                    if (isKnockout)
                    {
                        if (!settings.CountKnockouts) return;
                        if (_knockoutsInCurrentBattle.ContainsKey(killerHero))
                            _knockoutsInCurrentBattle[killerHero]++;
                        else
                            _knockoutsInCurrentBattle[killerHero] = 1;
                    }
                    else
                    {
                        if (_killsInCurrentBattle.ContainsKey(killerHero))
                            _killsInCurrentBattle[killerHero]++;
                        else
                            _killsInCurrentBattle[killerHero] = 1;
                    }
                    return;
                }

                // Вариант 2: Автобой другого отряда/каравана/осады клана на карте
                if (mapEvent == null || mapEvent.IsFinalized || !settings.CountClanSimulatedBattles) return;

                if (!_remoteClanBattles.TryGetValue(mapEvent, out BattleTally tally))
                {
                    PruneFinalizedRemoteBattles();
                    tally = new BattleTally();
                    _remoteClanBattles[mapEvent] = tally;
                }

                JustPointsLogger.Info(
                    $"Simulated finishing strike (Clan Remote [{mapEvent.EventType}]): Hero='{killerHero.Name}' ({killerHero.StringId}), " +
                    $"Victim='{struckTroop.Name}', Damage={damage}, IsKnockout={isKnockout}");

                if (isKnockout)
                {
                    if (!settings.CountKnockouts) return;
                    if (tally.Knockouts.ContainsKey(killerHero))
                        tally.Knockouts[killerHero]++;
                    else
                        tally.Knockouts[killerHero] = 1;
                }
                else
                {
                    if (tally.Kills.ContainsKey(killerHero))
                        tally.Kills[killerHero]++;
                    else
                        tally.Kills[killerHero] = 1;
                }
            }
            catch (Exception ex) { LogError("OnSimulatedHitInternal", ex); }
        }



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
        // МИГРАЦИЯ И АВТООЧИСТКА СТАРЫХ КАРЬЕР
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

        private void CleanupOrphanedCampaignFolders(string currentCampaignId)
        {
            try
            {
                string savesRoot = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                    "Mount and Blade II Bannerlord", "Game Saves");

                if (!Directory.Exists(savesRoot))
                {
                    JustPointsLogger.Warn($"CleanupOrphaned: Game Saves folder not found at '{savesRoot}'.");
                    return;
                }

                var activeCampaignIds = new HashSet<string>(StringComparer.Ordinal);
                string safeCurrentId = SanitizeFolderName(currentCampaignId);
                if (!string.IsNullOrEmpty(safeCurrentId))
                    activeCampaignIds.Add(safeCurrentId);

                string[] savFiles = Directory.GetFiles(savesRoot, "*.sav", SearchOption.AllDirectories);
                foreach (string savPath in savFiles)
                {
                    string id = ExtractUniqueGameIdFromSave(savPath);
                    if (!string.IsNullOrEmpty(id))
                        activeCampaignIds.Add(id);
                }

                JustPointsLogger.Info($"CleanupOrphaned: Scanned {savFiles.Length} save file(s), found {activeCampaignIds.Count} active CampaignId(s).");

                if (!Directory.Exists(DataFolder)) return;

                DateTime ageThreshold = DateTime.Now.AddDays(-1);
                foreach (string dir in Directory.GetDirectories(DataFolder))
                {
                    string folderName = Path.GetFileName(dir);
                    if (string.IsNullOrEmpty(folderName)) continue;
                    if (string.Equals(folderName, "Logs", StringComparison.OrdinalIgnoreCase)) continue;

                    if (activeCampaignIds.Contains(folderName)) continue;

                    DirectoryInfo di = new DirectoryInfo(dir);
                    if (di.LastWriteTime > ageThreshold)
                    {
                        JustPointsLogger.Info($"CleanupOrphaned: Keeping recent folder '{folderName}' (modified {di.LastWriteTime}).");
                        continue;
                    }

                    try
                    {
                        Directory.Delete(dir, true);
                        JustPointsLogger.Info($"CleanupOrphaned: Deleted orphaned campaign folder '{folderName}'.");
                    }
                    catch (Exception ex)
                    {
                        LogError($"CleanupOrphaned.Delete({folderName})", ex);
                    }
                }
            }
            catch (Exception ex)
            {
                LogError("CleanupOrphanedCampaignFolders", ex);
            }
        }

        private static string ExtractUniqueGameIdFromSave(string savPath)
        {
            try
            {
                using (var fs = new FileStream(savPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    const string marker = "\"UniqueGameId\":\"";
                    const int maxHeaderBytes = 1024 * 1024;
                    byte[] chunk = new byte[4096];
                    var sb = new StringBuilder();
                    int totalRead = 0;

                    while (totalRead < maxHeaderBytes)
                    {
                        int read = fs.Read(chunk, 0, chunk.Length);
                        if (read <= 0) break;
                        totalRead += read;
                        sb.Append(Encoding.UTF8.GetString(chunk, 0, read));
                        string current = sb.ToString();
                        int idx = current.IndexOf(marker, StringComparison.Ordinal);
                        if (idx >= 0)
                        {
                            int start = idx + marker.Length;
                            int end = current.IndexOf('"', start);
                            if (end > start)
                            {
                                string rawId = current.Substring(start, end - start);
                                return SanitizeFolderName(rawId);
                            }
                        }
                        if (current.IndexOf("}}", StringComparison.Ordinal) >= 0)
                            break;
                    }
                    return null;
                }
            }
            catch
            {
                return null;
            }
        }
        // =====================================================================
        // ИНТЕГРАЦИЯ С HERO'S PATH
        // =====================================================================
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
                Type charUtilsType = hpAssembly.GetType("HeroPathAutoBuildAssignment.Utils.CharacterUtils");
                Type targetType = hpAssembly.GetType("HeroPathAutoBuildAssignment.Models.HeroAutoAssignTarget");
                Type autoAssignType = hpAssembly.GetType("HeroPathAutoBuildAssignment.Behaviors.AutoAssign");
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
        private static void TryTriggerHerosPath(Hero hero)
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
                !CanHeroSpendMoreFocus(hero) &&
                CanHeroSpendMoreAttributes(hero))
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
                    while (hero.HeroDeveloper.UnspentAttributePoints > 0 && CanHeroSpendMoreAttributes(hero))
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
        // =====================================================================
        // ЖИЗНЕННЫЙ ЦИКЛ
        // =====================================================================
        protected override void OnSubModuleLoad()
        {
            base.OnSubModuleLoad();
            Current = this;
            try
            {
                _harmony = new Harmony("bannerlord.mod.justpoints");

                JustPointsCharacterTooltipPatch.Apply(_harmony);
                JustPointsSimulationPatch.Apply(_harmony);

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
                CampaignEvents.OnBeforeSaveEvent.AddNonSerializedListener(this, OnBeforeSave);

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
            ResetBattleStats();
            _remoteClanBattles.Clear();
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
                $"[{context}] Settings: EnableMod={s.EnableMod}, HerosPath={s.EnableHerosPathIntegration}, Notify={s.ShowNotifications}, " +
                $"SimBattles={s.CountSimulatedBattles}, ClanSimBattles={s.CountClanSimulatedBattles}, Knockouts={s.CountKnockouts}(1:{s.KnockoutsPerKill}), EnableLogging={s.EnableLogging} | " +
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
                    int koTotal = settings?.GetKnockoutsForHero(hero) ?? 0;
                    int kFocus = settings?.GetKillsForFocus(hero) ?? 0;
                    int kAttr = settings?.GetKillsForAttribute(hero) ?? 0;
                    details.Add(
                    $"  - {hero.Name} (Id={hero.StringId}, Role={role}, State={state}, Lvl={hero.Level}, Party='{partyName}', " +
                    $"UnspentF={unspentF}[CanSpend={canF}], UnspentA={unspentA}[CanSpend={canA}], Saved:Kills={kTotal}/KO={koTotal}/F={kFocus}/A={kAttr})");
                }
                JustPointsLogger.Info($"[{context}] Clan '{mainHero.Clan.Name}' Heroes ({details.Count}):{Environment.NewLine}{string.Join(Environment.NewLine, details)}");
            }
            catch (Exception ex) { LogError($"LogClanHeroesSnapshot({context})", ex); }
        }
        // =====================================================================
        // ФЛАГ «НАСТОЯЩИЙ БОЙ», АВТОБОЙ И ТЕЛЕМЕТРИЯ БИТВЫ
        // =====================================================================
        private void ResetBattleStats()
        {
            _killsInCurrentBattle.Clear();
            _knockoutsInCurrentBattle.Clear();
            _loggedFirstKillHeroesInBattle.Clear();
            _fallbackDetectorUsedInBattle = false;
            _statTotalDeaths = 0;
            _statTotalUnconscious = 0;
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
                    JustPointsLogger.BlankLine();
                    JustPointsLogger.Info(
                    $"Battle started: EventType={mapEvent.EventType}, IsPlayerMapEvent={mapEvent.IsPlayerMapEvent}, " +
                    $"IsHideout={mapEvent.EventType == MapEvent.BattleTypes.Hideout}, Pos={mapEvent.Position}, " +
                    $"Attacker='{attackerParty?.Name}', Defender='{defenderParty?.Name}', Involved=[{involved}]");
                }
            }
            catch (Exception ex) { LogError("OnMapEventStarted", ex); }
        }
        /*        private void OnScoreHit(CharacterObject affectedCharacter, CharacterObject affectorCharacter, WeaponComponentData attackerWeapon, bool isBlocked, bool isSiegeEngineHit, in Blow blow, in AttackCollisionData collisionData, float damagedHp, float hitDistance, float shotDifficulty)
                {
                    try
                    {
                        // Срабатывает только для автобоёв (когда нет активной 3D-миссии)
                        if (Mission.Current != null) return;
                        var settings = JustPointsSettings.Instance;
                        if (settings == null || !settings.EnableMod || !settings.CountSimulatedBattles) return;
                        if (!_isInRealBattle) return;
                        if (affectedCharacter == null || affectorCharacter == null) return;
                        if (affectorCharacter.HeroObject == null) return;
                        if (affectedCharacter.HitPoints > 0) return;
                        Hero killerHero = affectorCharacter.HeroObject;
                        if (!IsClanHeroForCounting(killerHero)) return;
                        bool isKnockout = blow.DamageType == DamageTypes.Blunt;
                        if (isKnockout)
                        {
                            if (_knockoutsInCurrentBattle.ContainsKey(killerHero))
                                _knockoutsInCurrentBattle[killerHero]++;
                            else
                                _knockoutsInCurrentBattle[killerHero] = 1;
                        }
                        else
                        {
                            if (_killsInCurrentBattle.ContainsKey(killerHero))
                                _killsInCurrentBattle[killerHero]++;
                            else
                                _killsInCurrentBattle[killerHero] = 1;
                        }
                    }
                    catch (Exception ex) { LogError("OnScoreHit", ex); }
                }
            */
        private void OnMapEventEnded(MapEvent mapEvent)
        {
            try
            {
                // 1. Проверяем, не закончился ли удалённый бой с участием наших членов клана
                if (mapEvent != null && _remoteClanBattles.TryGetValue(mapEvent, out BattleTally remoteTally))
                {
                    _remoteClanBattles.Remove(mapEvent);
                    ProcessBattleTally(mapEvent, remoteTally.Kills, remoteTally.Knockouts, isRemoteClanBattle: true);
                }

                // 2. Проверяем бой с участием главного отряда игрока
                var mainParty = MobileParty.MainParty?.Party;
                bool isPlayerEvent = mapEvent != null &&
                    (mapEvent.IsPlayerMapEvent || (mainParty != null && mapEvent.InvolvedParties.Contains(mainParty)));

                if (!isPlayerEvent && !_isInRealBattle)
                    return;

                bool wasInBattle = _isInRealBattle;
                _isInRealBattle = false;
                if (!wasInBattle && _killsInCurrentBattle.Count == 0 && _knockoutsInCurrentBattle.Count == 0 && _statTotalDeaths == 0)
                    return;

                JustPointsLogger.Info(
                $"Battle ended: EventType={mapEvent?.EventType.ToString() ?? "null"}, WinningSide={mapEvent?.WinningSide.ToString() ?? "null"}, " +
                $"TrackedKillers={_killsInCurrentBattle.Count}, TrackedKnockouters={_knockoutsInCurrentBattle.Count}, FallbackUsed={_fallbackDetectorUsedInBattle} | " +
                $"MissionStats(Deaths={_statTotalDeaths}, Unconscious={_statTotalUnconscious}, NoBattle={_statNoBattle}, NotHuman={_statNotHuman}, NotEnemy={_statNotEnemy}, NoHero={_statNoHero}, OtherClan={_statOtherClan}, DeadKiller={_statDeadKiller})");

                ProcessBattleTally(mapEvent, _killsInCurrentBattle, _knockoutsInCurrentBattle, isRemoteClanBattle: false);
                ResetBattleStats();
            }
            catch (Exception ex) { LogError("OnMapEventEnded", ex); }
        }

        private void ProcessBattleTally(MapEvent mapEvent, Dictionary<Hero, int> killsDict, Dictionary<Hero, int> knockoutsDict, bool isRemoteClanBattle)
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
            SaveData();
            LogClanHeroesSnapshot(isRemoteClanBattle ? "PostRemoteBattle" : "PostBattle");
            JustPointsLogger.BlankLine();
        }
        public void OnAgentRemovedInternal(Agent affectedAgent, Agent affectorAgent, AgentState agentState, KillingBlow killingBlow)
        {
            try
            {
                bool isKill = agentState == AgentState.Killed;
                bool isUnconscious = agentState == AgentState.Unconscious;
                if (!isKill && !isUnconscious) return;
                if (isKill) _statTotalDeaths++;
                else _statTotalUnconscious++;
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
                if (!(affectorAgent.Character is CharacterObject killerChar) || killerChar.HeroObject == null)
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
                if (isKill)
                {
                    if (_killsInCurrentBattle.ContainsKey(killerHero))
                        _killsInCurrentBattle[killerHero]++;
                    else
                        _killsInCurrentBattle[killerHero] = 1;
                }
                else
                {
                    var settings = JustPointsSettings.Instance;
                    if (settings != null && settings.CountKnockouts)
                    {
                        if (_knockoutsInCurrentBattle.ContainsKey(killerHero))
                            _knockoutsInCurrentBattle[killerHero]++;
                        else
                            _knockoutsInCurrentBattle[killerHero] = 1;
                    }
                }
                if (isKill && !_loggedFirstKillHeroesInBattle.Contains(killerHero.StringId))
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
        // НАЧИСЛЕНИЕ ОЧКОВ И ЕДИНОЕ УВЕДОМЛЕНИЕ ЗА БОЙ
        // =====================================================================
        private void ProcessHeroAwards(Hero hero, bool isPlayer, bool isFamily, bool isCompanion,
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
                    catch (Exception ex) { LogError("DisplayMessage(Summary)", ex); }
                }
                if (awardedFocus > 0 || awardedAttr > 0)
                {
                    TryTriggerHerosPath(hero);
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
                _remoteClanBattles.Clear();
                LogCurrentSettingsSnapshot("OnNewGameCreated");
                CleanupOrphanedCampaignFolders(id);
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
                _remoteClanBattles.Clear();
                LogCurrentSettingsSnapshot("OnGameLoaded");
                CleanupOrphanedCampaignFolders(id);
                LoadData();
                CleanupStaleHeroes();
                CleanupUnspendablePoints();
                LogClanHeroesSnapshot("OnGameLoaded");
            }
            catch (Exception ex) { LogError("OnGameLoaded", ex); }
        }

        private void OnBeforeSave()
        {
            try
            {
                SaveData();
            }
            catch (Exception ex)
            {
                LogError("OnBeforeSave", ex);
            }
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
                settings.ClearAllRuntimeData();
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
                                settings.SetKillsForHeroById(heroId, kills);
                            break;
                        case "KO":
                            if (int.TryParse(value, out int ko))
                                settings.SetKnockoutsForHeroById(heroId, ko);
                            break;
                        case "Focus":
                            if (int.TryParse(value, out int fk))
                                settings.SetKillsForFocusById(heroId, fk);
                            break;
                        case "Attr":
                            if (int.TryParse(value, out int ak))
                                settings.SetKillsForAttributeById(heroId, ak);
                            break;
                    }
                }
                JustPointsLogger.Info(
                $"LoadData completed from '{filePath}': " +
                $"Kills=[{FormatDict(settings.GetAllKills())}], " +
                $"KO=[{FormatDict(settings.GetAllKnockouts())}], " +
                $"Focus=[{FormatDict(settings.GetAllKillsForFocus())}], " +
                $"Attr=[{FormatDict(settings.GetAllKillsForAttribute())}]");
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
                foreach (var kvp in settings.GetAllKills())
                    if (!string.IsNullOrEmpty(kvp.Key))
                        lines.Add($"Kills|{kvp.Key}|{kvp.Value}");
                foreach (var kvp in settings.GetAllKnockouts())
                    if (!string.IsNullOrEmpty(kvp.Key))
                        lines.Add($"KO|{kvp.Key}|{kvp.Value}");
                foreach (var kvp in settings.GetAllKillsForFocus())
                    if (!string.IsNullOrEmpty(kvp.Key))
                        lines.Add($"Focus|{kvp.Key}|{kvp.Value}");
                foreach (var kvp in settings.GetAllKillsForAttribute())
                    if (!string.IsNullOrEmpty(kvp.Key))
                        lines.Add($"Attr|{kvp.Key}|{kvp.Value}");
                AtomicWriteAllLines(filePath, lines);
                JustPointsLogger.Info(
                $"SaveData completed to '{filePath}': " +
                $"Kills=[{FormatDict(settings.GetAllKills())}], " +
                $"KO=[{FormatDict(settings.GetAllKnockouts())}], " +
                $"Focus=[{FormatDict(settings.GetAllKillsForFocus())}], " +
                $"Attr=[{FormatDict(settings.GetAllKillsForAttribute())}]");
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
                var killsDict = settings.GetAllKills();
                var koDict = settings.GetAllKnockouts();
                var focusDict = settings.GetAllKillsForFocus();
                var attrDict = settings.GetAllKillsForAttribute();
                var staleKills = killsDict.Keys.Where(id => !currentIds.Contains(id)).ToList();
                foreach (var id in staleKills) killsDict.Remove(id);
                var staleKo = koDict.Keys.Where(id => !currentIds.Contains(id)).ToList();
                foreach (var id in staleKo) koDict.Remove(id);
                var staleFocus = focusDict.Keys.Where(id => !currentIds.Contains(id)).ToList();
                foreach (var id in staleFocus) focusDict.Remove(id);
                var staleAttr = attrDict.Keys.Where(id => !currentIds.Contains(id)).ToList();
                foreach (var id in staleAttr) attrDict.Remove(id);
                int totalRemoved = staleKills.Count + staleKo.Count + staleFocus.Count + staleAttr.Count;
                if (totalRemoved > 0)
                {
                    JustPointsLogger.Info($"CleanupStaleHeroes removed {totalRemoved} stale entries.");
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
    // MISSION BEHAVIOR — для счётчика убийств и оглушений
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
