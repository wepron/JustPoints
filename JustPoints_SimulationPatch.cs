using HarmonyLib;
using System;
using System.Reflection;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.MapEvents;

namespace JustPoints
{
    public static class JustPointsSimulationPatch
    {
        private static bool _applied = false;
        private static bool _lastSimulatedStrikeWasKnockout = false;

        public static void Apply(Harmony harmony)
        {
            if (_applied || harmony == null) return;
            _applied = true;

            try
            {
                Type sideType = typeof(MapEventSide);

                MethodInfo woundedMethod = sideType.GetMethod(
                    "OnTroopWounded",
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                if (woundedMethod != null)
                {
                    harmony.Patch(woundedMethod,
                        postfix: new HarmonyMethod(typeof(JustPointsSimulationPatch).GetMethod(nameof(OnTroopWoundedPostfix), BindingFlags.Public | BindingFlags.Static)));
                }

                MethodInfo killedMethod = sideType.GetMethod(
                    "OnTroopKilled",
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                if (killedMethod != null)
                {
                    harmony.Patch(killedMethod,
                        postfix: new HarmonyMethod(typeof(JustPointsSimulationPatch).GetMethod(nameof(OnTroopKilledPostfix), BindingFlags.Public | BindingFlags.Static)));
                }

                MethodInfo rewardMethod = sideType.GetMethod(
                    "ApplySimulatedHitRewardToSelectedTroop",
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                if (rewardMethod != null)
                {
                    harmony.Patch(rewardMethod,
                        postfix: new HarmonyMethod(typeof(JustPointsSimulationPatch).GetMethod(nameof(ApplySimulatedHitRewardPostfix), BindingFlags.Public | BindingFlags.Static)));
                }

                JustPointsLogger.Info($"Harmony patched MapEventSide simulation methods (Wounded={woundedMethod != null}, Killed={killedMethod != null}, Reward={rewardMethod != null}).");
            }
            catch (Exception ex)
            {
                JustPointsLogger.Error("JustPointsSimulationPatch.Apply", ex);
            }
        }

        public static void OnTroopWoundedPostfix()
        {
            _lastSimulatedStrikeWasKnockout = true;
        }

        public static void OnTroopKilledPostfix()
        {
            _lastSimulatedStrikeWasKnockout = false;
        }

        public static void ApplySimulatedHitRewardPostfix(
            MapEventSide __instance,
            CharacterObject strikerTroop,
            CharacterObject attackedTroop,
            int damage,
            bool isFinishingStrike)
        {
            try
            {
                if (!isFinishingStrike) return;

                bool isKnockout = _lastSimulatedStrikeWasKnockout;
                _lastSimulatedStrikeWasKnockout = false;

                if (strikerTroop == null || attackedTroop == null) return;
                if (strikerTroop.HeroObject == null) return;

                MapEvent mapEvent = __instance?.MapEvent;
                JustPointsSubModule.Current?.OnSimulatedHitInternal(mapEvent, strikerTroop, attackedTroop, damage, isKnockout);
            }
            catch (Exception ex)
            {
                JustPointsLogger.Error("ApplySimulatedHitRewardPostfix", ex);
            }
        }
    }
}
