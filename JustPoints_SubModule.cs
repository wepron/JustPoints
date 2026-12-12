using HarmonyLib;
using System;
using System.Collections.Generic;
using System.Reflection;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.ModuleManager;
using TaleWorlds.MountAndBlade;
using Bannerlord.UIExtenderEx;

namespace JustPoints
{
    public class JustPointsSubModule : MBSubModuleBase
    {
        public static JustPointsSubModule Current { get; private set; }

        private Harmony _harmony;
        private UIExtender _uiExtender;
        private readonly JustPointsBattleTracker _battleTracker = new JustPointsBattleTracker();
        private bool _isGameFullyLoaded = false;

        internal bool IsGameFullyLoaded => _isGameFullyLoaded;

        public void OnSimulatedHitInternal(MapEvent mapEvent, CharacterObject strikerTroop, CharacterObject struckTroop, int damage, bool isKnockout)
        {
            _battleTracker.OnSimulatedHit(mapEvent, strikerTroop, struckTroop, damage, isKnockout);
        }

        internal void OnAgentRemovedInternal(Agent affectedAgent, Agent affectorAgent, AgentState agentState, KillingBlow killingBlow)
        {
            _battleTracker.OnAgentRemoved(affectedAgent, affectorAgent, agentState, killingBlow);
        }

        protected override void OnSubModuleLoad()
        {
            base.OnSubModuleLoad();
            Current = this;

            try
            {
                _harmony = new Harmony("bannerlord.mod.justpoints");

                JustPointsCharacterTooltipPatch.Apply(_harmony);
                JustPointsSimulationPatch.Apply(_harmony);

                // Инициализация UIExtenderEx (находит все [PrefabExtension] и [ViewModelMixin] в нашей сборке)
                _uiExtender = UIExtender.Create("JustPoints");
                _uiExtender.Register(typeof(JustPointsSubModule).Assembly);
                _uiExtender.Enable();

                string modVer = Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? "unknown";
                string appVer = ApplicationVersion.FromParametersFile().ToString();
                string runtimeVer = Environment.Version?.ToString() ?? "unknown";
                JustPointsLogger.Info($"=== SubModule Loaded | ModVer={modVer} | AppVer={appVer} | Runtime={runtimeVer} ===");
                JustPointsLogger.Info($"DataFolder='{JustPointsStorage.DataFolder}' | LogsFolder='{JustPointsLogger.LogsFolder}'");
                LogActiveModules();
            }
            catch (Exception ex)
            {
                JustPointsLogger.Error("OnSubModuleLoad", ex);
            }
        }

        protected override void OnSubModuleUnloaded()
        {
            try
            {
                _uiExtender?.Disable();
                _harmony?.UnpatchAll("bannerlord.mod.justpoints");
            }
            catch (Exception ex)
            {
                JustPointsLogger.Error("OnSubModuleUnloaded", ex);
            }
            base.OnSubModuleUnloaded();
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

                CampaignEvents.MapEventStarted.AddNonSerializedListener(this, _battleTracker.OnMapEventStarted);
                CampaignEvents.MapEventEnded.AddNonSerializedListener(this, _battleTracker.OnMapEventEnded);
                CampaignEvents.OnNewGameCreatedEvent.AddNonSerializedListener(this, OnCampaignReady);
                CampaignEvents.OnGameLoadedEvent.AddNonSerializedListener(this, OnCampaignReady);
                CampaignEvents.OnBeforeSaveEvent.AddNonSerializedListener(this, OnBeforeSave);

                JustPointsLogger.Info("Campaign event listeners registered successfully.");
            }
            catch (Exception ex)
            {
                JustPointsLogger.Error("OnGameStart", ex);
            }
        }

        public override void OnGameEnd(Game game)
        {
            JustPointsLogger.Info("OnGameEnd called.");
            try { JustPointsStorage.SaveData(); } catch (Exception ex) { JustPointsLogger.Error("SaveData (OnGameEnd)", ex); }

            _isGameFullyLoaded = false;
            _battleTracker.ResetAll();

            try { base.OnGameEnd(game); } catch (Exception ex) { JustPointsLogger.Error("base.OnGameEnd", ex); }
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
                    _battleTracker.OnBattleMissionInitialized();
                    string playerMapEventType = MapEvent.PlayerMapEvent?.EventType.ToString() ?? "null";
                    JustPointsLogger.Info($"Mission init: Scene='{mission.SceneName ?? "unknown"}', CombatType={mission.CombatType}, IsInRealBattle={_battleTracker.IsInRealBattle}, PlayerMapEvent={playerMapEventType}");
                }
            }
            catch (Exception ex)
            {
                JustPointsLogger.Error("OnMissionBehaviorInitialize", ex);
            }
        }


        private void OnCampaignReady(CampaignGameStarter starter)
        {
            try
            {
                string id = Campaign.Current?.UniqueGameId ?? "null";
                JustPointsLogger.Info($"Campaign ready fired. CampaignId='{id}'");
                _isGameFullyLoaded = true;
                _battleTracker.ClearRemoteBattles();

                JustPointsProgression.LogCurrentSettingsSnapshot("CampaignReady");
                JustPointsStorage.CleanupOrphanedCampaignFolders(id);
                JustPointsStorage.LoadData();
                JustPointsStorage.CleanupStaleHeroes(_isGameFullyLoaded);
                JustPointsProgression.CleanupUnspendablePoints();
                JustPointsProgression.LogClanHeroesSnapshot("CampaignReady");
            }
            catch (Exception ex)
            {
                JustPointsLogger.Error("OnCampaignReady", ex);
            }
        }

        private void OnBeforeSave()
        {
            try
            {
                JustPointsStorage.SaveData();
            }
            catch (Exception ex)
            {
                JustPointsLogger.Error("OnBeforeSave", ex);
            }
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
                        list.Add($"{mod.Id}({mod.Version})");
                }
                JustPointsLogger.Info($"Active Modules ({list.Count}): {string.Join(", ", list)}");
            }
            catch (Exception ex)
            {
                JustPointsLogger.Error("LogActiveModules", ex);
            }
        }
    }
}
