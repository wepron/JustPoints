using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;
using static TaleWorlds.MountAndBlade.Mission;

namespace JustPoints
{
    internal sealed class JustPointsBattleTracker
    {
        private class BattleContext
        {
            public readonly Dictionary<Hero, BattleParticipantRecord> Records = new Dictionary<Hero, BattleParticipantRecord>();
            public readonly Dictionary<Hero, BattleSideEnum> Sides = new Dictionary<Hero, BattleSideEnum>();

            public BattleParticipantRecord GetOrCreateRecord(Hero hero)
            {
                if (!Records.TryGetValue(hero, out var rec))
                {
                    rec = new BattleParticipantRecord();
                    Records[hero] = rec;
                }
                return rec;
            }
        }

        private readonly Dictionary<MapEvent, BattleContext> _remoteClanBattles = new Dictionary<MapEvent, BattleContext>();
        private BattleContext _currentPlayerBattle = new BattleContext();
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
            _currentPlayerBattle = new BattleContext();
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

        public void OnBattleMissionInitialized()
        {
            try
            {
                if (!_isInRealBattle) return;
                Hero mainHero = Hero.MainHero;
                if (mainHero != null && !mainHero.IsWounded && JustPointsProgression.IsClanHeroForCounting(mainHero))
                {
                    var rec = _currentPlayerBattle.GetOrCreateRecord(mainHero);
                    rec.Participated = true;
                    if (mainHero.PartyBelongedTo?.LeaderHero == mainHero)
                        rec.IsCommander = true;
                }
            }
            catch (Exception ex)
            {
                JustPointsLogger.Error("OnBattleMissionInitialized", ex);
            }
        }

        private static void RegisterHealthyClanParticipants(MapEvent mapEvent, BattleContext context)
        {
            if (mapEvent == null || context == null) return;
            try
            {
                Hero mainHero = Hero.MainHero;
                foreach (PartyBase party in mapEvent.InvolvedParties)
                {
                    if (party?.MemberRoster == null) continue;
                    BattleSideEnum side = party.Side;

                    for (int i = 0; i < party.MemberRoster.Count; i++)
                    {
                        var element = party.MemberRoster.GetElementCopyAtIndex(i);
                        Hero hero = element.Character?.HeroObject;
                        if (hero == null || !JustPointsProgression.IsClanHeroForCounting(hero)) continue;

                        if (!context.Sides.ContainsKey(hero))
                            context.Sides[hero] = side;

                        // ГГ не участвует в авторасчёте ("Отправить войска"), его участие фиксируем только при старте миссии или реальном ударе
                        if (hero == mainHero) continue;

                        if (!hero.IsWounded)
                        {
                            var rec = context.GetOrCreateRecord(hero);
                            rec.Participated = true;
                            if (party.LeaderHero == hero || hero.PartyBelongedTo?.LeaderHero == hero)
                                rec.IsCommander = true;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                JustPointsLogger.Error("RegisterHealthyClanParticipants", ex);
            }
        }

        private BattleContext GetOrCreateRemoteBattleContext(MapEvent mapEvent)
        {
            if (!_remoteClanBattles.TryGetValue(mapEvent, out BattleContext ctx))
            {
                PruneFinalizedRemoteBattles();
                ctx = new BattleContext();
                RegisterHealthyClanParticipants(mapEvent, ctx);
                _remoteClanBattles[mapEvent] = ctx;
            }
            return ctx;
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

                    if (_remoteClanBattles.TryGetValue(mapEvent, out BattleContext existingRemote))
                    {
                        _remoteClanBattles.Remove(mapEvent);
                        foreach (var kvp in existingRemote.Records)
                            _currentPlayerBattle.Records[kvp.Key] = kvp.Value;
                        foreach (var kvp in existingRemote.Sides)
                            _currentPlayerBattle.Sides[kvp.Key] = kvp.Value;
                    }

                    RegisterHealthyClanParticipants(mapEvent, _currentPlayerBattle);

                    string involved = string.Join(", ", mapEvent.InvolvedParties.Select(p => $"{p?.Name}(Side={p?.Side})"));
                    JustPointsLogger.BlankLine();
                    JustPointsLogger.Info(
                        $"Battle started: EventType={mapEvent.EventType}, IsPlayerMapEvent={mapEvent.IsPlayerMapEvent}, " +
                        $"IsHideout={mapEvent.EventType == MapEvent.BattleTypes.Hideout}, Pos={mapEvent.Position}, " +
                        $"Attacker='{attackerParty?.Name}', Defender='{defenderParty?.Name}', Involved=[{involved}]");
                }
                else
                {
                    bool hasOurClan = false;
                    foreach (PartyBase p in mapEvent.InvolvedParties)
                    {
                        if (p?.Owner != null && JustPointsProgression.IsClanHeroForCounting(p.Owner))
                        {
                            hasOurClan = true;
                            break;
                        }
                        if (p?.LeaderHero != null && JustPointsProgression.IsClanHeroForCounting(p.LeaderHero))
                        {
                            hasOurClan = true;
                            break;
                        }
                    }

                    if (hasOurClan)
                    {
                        GetOrCreateRemoteBattleContext(mapEvent);
                    }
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
                if (mapEvent != null && _remoteClanBattles.TryGetValue(mapEvent, out BattleContext remoteCtx))
                {
                    _remoteClanBattles.Remove(mapEvent);
                    bool hasRemoteAction = mapEvent.WinningSide != BattleSideEnum.None ||
                        remoteCtx.Records.Values.Any(r => r.Kills > 0 || r.Knockouts > 0 || r.Downs > 0);
                    if (hasRemoteAction)
                    {
                        JustPointsProgression.ProcessBattleTally(mapEvent, remoteCtx.Records, remoteCtx.Sides, isRemoteClanBattle: true);
                    }
                }

                // 2. Проверяем бой с участием главного отряда игрока
                var mainParty = MobileParty.MainParty?.Party;
                bool isPlayerEvent = mapEvent != null &&
                    (mapEvent.IsPlayerMapEvent || (mainParty != null && mapEvent.InvolvedParties.Contains(mainParty)));

                if (!isPlayerEvent && !_isInRealBattle)
                    return;

                bool wasInBattle = _isInRealBattle;
                _isInRealBattle = false;
                if (!wasInBattle && _currentPlayerBattle.Records.Count == 0 && _statTotalDeaths == 0)
                    return;

                bool hasPlayerAction = (mapEvent != null && mapEvent.WinningSide != BattleSideEnum.None) ||
_statTotalDeaths > 0 || _statTotalUnconscious > 0 ||
_currentPlayerBattle.Records.Values.Any(r => r.Kills > 0 || r.Knockouts > 0 || r.Downs > 0);
                if (!hasPlayerAction)
                {
                    JustPointsLogger.Info($"Encounter ended without combat (WinningSide={mapEvent?.WinningSide.ToString() ?? "null"}), skipping battle stats.");
                    ResetBattleStats();
                    return;
                }
                if (_currentPlayerBattle.Sides.Count == 0 && mapEvent != null)
                {
                    RegisterHealthyClanParticipants(mapEvent, _currentPlayerBattle);
                }
                JustPointsLogger.Info(
                $"Battle ended: EventType={mapEvent?.EventType.ToString() ?? "null"}, WinningSide={mapEvent?.WinningSide.ToString() ?? "null"}, " +
                $"Participants={_currentPlayerBattle.Records.Count}, FallbackUsed={_fallbackDetectorUsedInBattle} | " +
                $"MissionStats(Deaths={_statTotalDeaths}, Unconscious={_statTotalUnconscious}, NoBattle={_statNoBattle}, NotHuman={_statNotHuman}, NotEnemy={_statNotEnemy}, NoHero={_statNoHero}, OtherClan={_statOtherClan}, DeadKiller={_statDeadKiller})");
                JustPointsProgression.ProcessBattleTally(mapEvent, _currentPlayerBattle.Records, _currentPlayerBattle.Sides, isRemoteClanBattle: false);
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
                if (Mission.Current != null && Mission.Current.CombatType == MissionCombatType.ArenaCombat)
                    return;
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
                if (affectedAgent == null) return;
                CharacterObject victimChar = affectedAgent.Character as CharacterObject;
                // 1. Сначала проверяем, не пал ли в бою герой НАШЕГО клана
                if (affectedAgent.IsHuman &&
                victimChar?.HeroObject != null &&
                JustPointsProgression.IsClanHeroForCounting(victimChar.HeroObject))
                {
                    Hero victimHero = victimChar.HeroObject;
                    var victimRec = _currentPlayerBattle.GetOrCreateRecord(victimHero);
                    victimRec.Participated = true;
                    if (victimHero.PartyBelongedTo?.LeaderHero == victimHero)
                        victimRec.IsCommander = true;
                    victimRec.RecordDown();
                    if (!_currentPlayerBattle.Sides.ContainsKey(victimHero) && affectedAgent.Team != null)
                        _currentPlayerBattle.Sides[victimHero] = affectedAgent.Team.Side;
                    JustPointsLogger.Info(
                    $"Clan hero downed in battle: '{victimHero.Name}' ({victimHero.StringId}), State={agentState}");
                }
                // 2. Затем проверяем, не совершил ли нейтрализацию герой НАШЕГО клана
                if (affectorAgent == null) return;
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
                int victimTier = victimChar?.Tier ?? 0;
                bool isHeroVictim = victimChar != null && (victimChar.IsHero || victimChar.HeroObject != null);
                var killerRec = _currentPlayerBattle.GetOrCreateRecord(killerHero);
                killerRec.Participated = true;
                if (killerHero.PartyBelongedTo?.LeaderHero == killerHero)
                    killerRec.IsCommander = true;
                killerRec.RecordTakedown(isKnockout: isUnconscious, victimTier: victimTier, isHeroVictim: isHeroVictim);
                if (!_currentPlayerBattle.Sides.ContainsKey(killerHero) && affectorAgent.Team != null)
                    _currentPlayerBattle.Sides[killerHero] = affectorAgent.Team.Side;
                if (isKill && !_loggedFirstKillHeroesInBattle.Contains(killerHero.StringId))
                {
                    _loggedFirstKillHeroesInBattle.Add(killerHero.StringId);
                    string victimName = affectedAgent.Character?.Name?.ToString() ?? "Unknown";
                    string weaponClass = killingBlow.WeaponClass.ToString();
                    JustPointsLogger.Info(
                    $"First kill in battle by '{killerHero.Name}' ({killerHero.StringId}): victim='{victimName}' (Tier={victimTier}, IsHero={isHeroVictim}), " +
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
                Hero victimHero = struckTroop.HeroObject;
                bool isClanKiller = killerHero != null && JustPointsProgression.IsClanHeroForCounting(killerHero);
                bool isClanVictim = victimHero != null && JustPointsProgression.IsClanHeroForCounting(victimHero);
                if (!isClanKiller && !isClanVictim) return;
                int victimTier = struckTroop.Tier;
                bool isHeroVictim = struckTroop.IsHero || victimHero != null;
                var mainParty = MobileParty.MainParty?.Party;
                bool isPlayerMapEvent = mapEvent != null &&
                (mapEvent.IsPlayerMapEvent || (mainParty != null && mapEvent.InvolvedParties.Contains(mainParty)));
                // Вариант 1: Автобой с участием главного отряда игрока
                if (isPlayerMapEvent)
                {
                    if (Mission.Current != null) return;
                    if (!settings.CountSimulatedBattles) return;
                    if (!_isInRealBattle) return;
                    if (isClanVictim)
                    {
                        var vRec = _currentPlayerBattle.GetOrCreateRecord(victimHero);
                        vRec.Participated = true;
                        if (victimHero.PartyBelongedTo?.LeaderHero == victimHero)
                            vRec.IsCommander = true;
                        vRec.RecordDown();
                        JustPointsLogger.Info(
                        $"Simulated down (Player Party): Hero='{victimHero.Name}' ({victimHero.StringId}), Attacker='{strikerTroop.Name}', Damage={damage}");
                    }
                    if (isClanKiller)
                    {
                        var kRec = _currentPlayerBattle.GetOrCreateRecord(killerHero);
                        kRec.Participated = true;
                        if (killerHero.PartyBelongedTo?.LeaderHero == killerHero)
                            kRec.IsCommander = true;
                        kRec.RecordTakedown(isKnockout, victimTier, isHeroVictim);
                        JustPointsLogger.Info(
                        $"Simulated finishing strike (Player Party): Hero='{killerHero.Name}' ({killerHero.StringId}), " +
                        $"Victim='{struckTroop.Name}' (Tier={victimTier}), Damage={damage}, IsKnockout={isKnockout}");
                    }
                    return;
                }
                // Вариант 2: Автобой другого отряда/каравана/осады клана на карте
                if (mapEvent == null || mapEvent.IsFinalized || !settings.CountClanSimulatedBattles) return;
                BattleContext remoteCtx = GetOrCreateRemoteBattleContext(mapEvent);
                if (isClanVictim)
                {
                    var vRec = remoteCtx.GetOrCreateRecord(victimHero);
                    vRec.Participated = true;
                    if (victimHero.PartyBelongedTo?.LeaderHero == victimHero)
                        vRec.IsCommander = true;
                    vRec.RecordDown();
                    JustPointsLogger.Info(
                    $"Simulated down (Clan Remote [{mapEvent.EventType}]): Hero='{victimHero.Name}' ({victimHero.StringId}), Attacker='{strikerTroop.Name}', Damage={damage}");
                }
                if (isClanKiller)
                {
                    var kRec = remoteCtx.GetOrCreateRecord(killerHero);
                    kRec.Participated = true;
                    if (killerHero.PartyBelongedTo?.LeaderHero == killerHero)
                        kRec.IsCommander = true;
                    kRec.RecordTakedown(isKnockout, victimTier, isHeroVictim);
                    JustPointsLogger.Info(
                    $"Simulated finishing strike (Clan Remote [{mapEvent.EventType}]): Hero='{killerHero.Name}' ({killerHero.StringId}), " +
                    $"Victim='{struckTroop.Name}' (Tier={victimTier}), Damage={damage}, IsKnockout={isKnockout}");
                }
            }
            catch (Exception ex)
            {
                JustPointsLogger.Error("OnSimulatedHit", ex);
            }
        }
    }
}