using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Creatures;
using SingleDog.Controllers;
using SingleDog.Util;
using System;
using System.Linq;
using System.Reflection;
using TaskHelper = MegaCrit.Sts2.Core.Helpers.TaskHelper;

namespace SingleDog.Patches;

/// <summary>
/// CombatManager patch set for squad state synchronization during combat.
/// </summary>
[HarmonyPatch]
public static class CombatManagerPatches
{
    [HarmonyTargetMethod]
    public static MethodBase? SetUpCombatTarget()
    {
        try
        {
            var type = ReflectionHelper.FindType("MegaCrit.Sts2.Core.Combat.CombatManager");
            if (type == null)
            {
                SingleDog.MainFile.Logger.Warn("CombatManagerPatches: CombatManager type not found.");
                return null;
            }

            var method = type.GetMethod("SetUpCombat",
                BindingFlags.Public |
                BindingFlags.Instance);

            if (method != null)
            {
                SingleDog.MainFile.Logger.Info($"CombatManagerPatches: target method resolved {type.Name}.SetUpCombat");
                return method;
            }

            SingleDog.MainFile.Logger.Warn("CombatManagerPatches: SetUpCombat method not found.");
            return null;
        }
        catch (Exception ex)
        {
            SingleDog.MainFile.Logger.Error($"SetUpCombatTarget failed: {ex}");
            return null;
        }
    }

    [HarmonyPostfix]
    public static void SetUpCombatPostfix()
    {
        try
        {
            SingleDog.MainFile.Logger.Info($"[SDDBG] SetUpCombatPostfix entered. Build={SingleDog.MainFile.BuildStamp}");
            CombatManagerPatchesState.LastProcessedPlayerRound = -1;
            SingleDog.MainFile.Logger.Info("Combat setup finished, initializing squad combat state.");
            SquadController.Instance.OnCombatStart();

            // 强制重新绑定 Player 实例（解决第二局游戏 PlayerInstance 失效问题）
            NativePlayerSwitchBridge.EnsureSlotsBoundToRuntimePlayers(forceRebind: true);

            // 动态注册结束回合拦截补丁（首次战斗时）
            EndTurnInterceptPatch.TryApplyPatch();
        }
        catch (Exception ex)
        {
            SingleDog.MainFile.Logger.Error($"SetUpCombatPostfix failed: {ex.Message}");
        }
    }
}

/// <summary>
/// Keep squad turn state aligned with actual player-round boundaries only.
/// </summary>
[HarmonyPatch]
public static class CombatManagerStartTurnPatch
{
    [HarmonyTargetMethod]
    public static MethodBase? TargetMethod()
    {
        try
        {
            var type = ReflectionHelper.FindType("MegaCrit.Sts2.Core.Combat.CombatManager");
            if (type == null)
            {
                return null;
            }

            var method = type.GetMethod("StartTurn",
                BindingFlags.Public |
                BindingFlags.NonPublic |
                BindingFlags.Instance);

            if (method != null)
            {
                SingleDog.MainFile.Logger.Info($"CombatManagerStartTurnPatch: target method resolved {type.Name}.StartTurn");
                return method;
            }

            return null;
        }
        catch (Exception ex)
        {
            SingleDog.MainFile.Logger.Error($"StartTurnTarget failed: {ex}");
            return null;
        }
    }

    [HarmonyPostfix]
    public static void Postfix(object __instance)
    {
        try
        {
            SingleDog.MainFile.Logger.Info($"[SDDBG] StartTurnPostfix entered. Build={SingleDog.MainFile.BuildStamp}");
            var combatState = __instance.GetType().GetField("_state",
                BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(__instance);
            if (combatState == null)
            {
                SingleDog.MainFile.Logger.Info("[SDDBG] StartTurnPostfix: combatState null.");
                return;
            }

            var currentSide = combatState.GetType().GetProperty("CurrentSide",
                BindingFlags.Public | BindingFlags.Instance)?.GetValue(combatState)?.ToString();
            if (!string.Equals(currentSide, "Player", StringComparison.Ordinal))
            {
                SingleDog.MainFile.Logger.Info($"[SDDBG] StartTurnPostfix: skipped because side={currentSide}.");
                return;
            }

            int roundNumber = combatState.GetType().GetProperty("RoundNumber",
                BindingFlags.Public | BindingFlags.Instance)?.GetValue(combatState) as int? ?? -1;
            if (roundNumber == CombatManagerPatchesState.LastProcessedPlayerRound)
            {
                SingleDog.MainFile.Logger.Info($"[SDDBG] StartTurnPostfix: skipped duplicate round={roundNumber}.");
                return;
            }

            CombatManagerPatchesState.LastProcessedPlayerRound = roundNumber;
            SingleDog.MainFile.Logger.Info($"Player round {roundNumber} started, resetting squad turn state.");
            SquadController.Instance.StartNewRound();
            NativePlayerSwitchBridge.EnsureSlotsBoundToRuntimePlayers(forceRebind: false);
            bool switched = NativePlayerSwitchBridge.SwitchToSquadIndex(SquadController.Instance.ActiveCharacterIndex);
            SingleDog.MainFile.Logger.Info($"[SDDBG] StartTurnPostfix native sync slot={SquadController.Instance.ActiveCharacterIndex}, switched={switched}");

            if (TestModeController.IsInstantWinEnabled)
            {
                TryInstantWinCombat(combatState);
            }
        }
        catch (Exception ex)
        {
            SingleDog.MainFile.Logger.Error($"StartTurnPostfix failed: {ex.Message}");
        }
    }

    private static void TryInstantWinCombat(object combatStateObj)
    {
        try
        {
            if (combatStateObj is not CombatState combatState)
            {
                SingleDog.MainFile.Logger.Warn("[TestMode] instant win skipped: combatState cast failed.");
                return;
            }

            var liveEnemies = combatState.Enemies.Where(enemy => enemy != null && enemy.IsAlive).ToList();
            if (liveEnemies.Count == 0)
            {
                return;
            }

            foreach (Creature enemy in liveEnemies)
            {
                enemy.SetCurrentHpInternal(0);
            }

            TaskHelper.RunSafely(CreatureCmd.Kill(liveEnemies, force: true));
            SingleDog.MainFile.Logger.Info($"[TestMode] instant win applied, killed {liveEnemies.Count} enemies.");
        }
        catch (Exception ex)
        {
            SingleDog.MainFile.Logger.Warn($"[TestMode] instant win failed: {ex.Message}");
        }
    }
}

internal static class CombatManagerPatchesState
{
    public static int LastProcessedPlayerRound { get; set; } = -1;
}

[HarmonyPatch]
public static class CombatManagerEndCombatPatch
{
    [HarmonyTargetMethod]
    public static MethodBase? TargetMethod()
    {
        try
        {
            var type = ReflectionHelper.FindType("MegaCrit.Sts2.Core.Combat.CombatManager");
            return type?.GetMethod("EndCombatInternal",
                BindingFlags.Public |
                BindingFlags.NonPublic |
                BindingFlags.Instance);
        }
        catch (Exception ex)
        {
            SingleDog.MainFile.Logger.Error($"EndCombatTarget failed: {ex}");
            return null;
        }
    }

    [HarmonyPostfix]
    public static void Postfix()
    {
        try
        {
            SquadController.Instance.OnCombatEnd();
            LocalPlayerContextHelper.TrySyncLocalContextToTrueLocalPlayer("[CombatEnd] sync true local player");
            SingleDog.MainFile.Logger.Info("[SDDBG] EndCombatPostfix: squad combat state cleaned.");
        }
        catch (Exception ex)
        {
            SingleDog.MainFile.Logger.Warn($"EndCombatPostfix failed: {ex.Message}");
        }
    }
}
