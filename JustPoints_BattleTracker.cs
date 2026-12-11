using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;

namespace JustPoints
{
    internal sealed class JustPointsBattleTracker
    {
        private class BattleTally
        {
            public readonly Dictionary<Hero, int> Kills = new Dictionary<Hero, int>();
            public readonly Dictionary<Hero, int> Knockouts = new Dictionary<Hero, int>();
        }

        private readonly Dictionary<MapEvent, BattleTally> _remoteClanBattles = new Dictionary<MapEvent, BattleTally>();
        private readonly Dictionary<Hero, int> _killsInCurrentBattle = new Dictionary<Hero, int>();
        private readonly Dictionary<Hero, int> _knockoutsInCurrentBattle = new Dictionary<Hero, int>();
        private readonly HashSet<string> _loggedFirstKillHeroesInBattle = new HashSet<string>();

        private bool _isInRealBattle = false;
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

        public bool IsInRealBattle => _isInRealBattle;

        public void ClearRemoteBattles()
        {
            _remoteClanBattles.Clear();
        }

        public void ResetAll()
        {
            _isInRealBattle = false;
            ResetBattleStats();
            _remoteClanBattles.Clear();
        }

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

        private void PruneFinalizedRemoteBattles()
        {
            if (_remoteClanBattles.Count == 0) return;

            var staleEvents = _remoteClanBattles.Keys
                .Where(e => e == null || e.IsFinalized)
                .ToList();

            foreach (var e in staleEvents)
                _remoteClanBattles.Remove(e);
        }

        public void OnMapEventStarted(MapEvent mapEvent, PartyBase attackerParty, PartyBase defenderParty)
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
            catch (Exception ex)
            {
                JustPointsLogger.Error("OnMapEventStarted", ex);
            }
        }

        public void OnMapEventEnded(MapEvent mapEvent)
        {
            try
            {
                // 1. Проверяем, не закончился ли удалённый бой с участием наших членов клана
                if (mapEvent != null && _remoteClanBattles.TryGetValue(mapEvent, out BattleTally remoteTally))
                {
                    _remoteClanBattles.Remove(mapEvent);
                    JustPointsProgression.ProcessBattleTally(mapEvent, remoteTally.Kills, remoteTally.Knockouts, isRemoteClanBattle: true);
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

                JustPointsProgression.ProcessBattleTally(mapEvent, _killsInCurrentBattle, _knockoutsInCurrentBattle, isRemoteClanBattle: false);
                ResetBattleStats();
            }
            catch (Exception ex)
            {
                JustPointsLogger.Error("OnMapEventEnded", ex);
            }
        }

        public void OnAgentRemoved(Agent affectedAgent, Agent affectorAgent, AgentState agentState, KillingBlow killingBlow)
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
                if (!JustPointsProgression.IsClanHeroForCounting(killerHero))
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
            catch (Exception ex)
            {
                JustPointsLogger.Error("OnAgentRemoved", ex);
            }
        }

        public void OnSimulatedHit(MapEvent mapEvent, CharacterObject strikerTroop, CharacterObject struckTroop, int damage, bool isKnockout)
        {
            try
            {
                var settings = JustPointsSettings.Instance;
                if (settings == null || !settings.EnableMod) return;
                if (strikerTroop == null || struckTroop == null) return;
                Hero killerHero = strikerTroop.HeroObject;
                if (killerHero == null || !JustPointsProgression.IsClanHeroForCounting(killerHero)) return;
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
            catch (Exception ex)
            {
                JustPointsLogger.Error("OnSimulatedHit", ex);
            }
        }
    }
}