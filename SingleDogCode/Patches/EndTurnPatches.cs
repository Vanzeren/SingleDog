using HarmonyLib;
using SingleDog.Controllers;
using SingleDog.Util;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace SingleDog.Patches;

/// <summary>
/// EndTurn V3:
/// - Prefix 拦截 CombatManager.SetReadyToEndTurn
/// - 非“全队最后一人”时，阻断原生整回合结束，仅做本角色结束+切下个角色
/// - 仅当全队都结束时才放行原生逻辑进入敌方回合
/// </summary>
public static class EndTurnInterceptPatch
{
    private static bool _applied;
    private static bool _inPrefix;

    private static readonly string[] ManagerTypeNames =
    {
        "MegaCrit.Sts2.Core.Combat.CombatManager",
    };

    public static void TryApplyPatch()
    {
        if (_applied) return;

        SingleDog.MainFile.Logger.Info("[EndTurnPatchV3] TryApplyPatch start.");

        var harmony = SingleDog.MainFile.Harmony;
        var prefixReady = new HarmonyMethod(typeof(EndTurnInterceptPatch)
            .GetMethod(nameof(OnSetReadyToEndTurnPrefix), BindingFlags.NonPublic | BindingFlags.Static));
        var postfixUndo = new HarmonyMethod(typeof(EndTurnInterceptPatch)
            .GetMethod(nameof(OnUndoReadyToEndTurnPostfix), BindingFlags.NonPublic | BindingFlags.Static));

        var setReadyFound = new List<MethodBase>();
        var undoFound = new List<MethodBase>();
        CollectCandidates(ManagerTypeNames, "SetReadyToEndTurn", minParamCount: 2, setReadyFound);
        CollectCandidates(ManagerTypeNames, "UndoReadyToEndTurn", minParamCount: 1, undoFound);

        if (setReadyFound.Count == 0)
        {
            SingleDog.MainFile.Logger.Warn("[EndTurnPatchV3] no SetReadyToEndTurn candidate found; auto switch inactive.");
            return;
        }

        foreach (var m in setReadyFound)
        {
            try
            {
                harmony.Patch(m, prefix: prefixReady);
                SingleDog.MainFile.Logger.Info($"[EndTurnPatchV3] patched {m.DeclaringType?.Name}.{m.Name} (prefix)");
            }
            catch (Exception ex)
            {
                SingleDog.MainFile.Logger.Warn($"[EndTurnPatchV3] failed to patch {m.DeclaringType?.Name}.{m.Name}: {ex.Message}");
            }
        }

        foreach (var m in undoFound)
        {
            try
            {
                harmony.Patch(m, postfix: postfixUndo);
                SingleDog.MainFile.Logger.Info($"[EndTurnPatchV3] patched {m.DeclaringType?.Name}.{m.Name} (postfix)");
            }
            catch (Exception ex)
            {
                SingleDog.MainFile.Logger.Warn($"[EndTurnPatchV3] failed to patch {m.DeclaringType?.Name}.{m.Name}: {ex.Message}");
            }
        }

        _applied = true;
    }

    private static void CollectCandidates(
        string[] typeNames, string methodName, int minParamCount, List<MethodBase> result)
    {
        foreach (var typeName in typeNames)
        {
            var t = ReflectionHelper.FindType(typeName, logFailures: false);
            if (t == null) continue;

            foreach (var m in t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
            {
                if (!string.Equals(m.Name, methodName, StringComparison.Ordinal))
                {
                    continue;
                }

                if (m.GetParameters().Length < minParamCount)
                {
                    continue;
                }

                if (!result.Contains(m))
                {
                    result.Add(m);
                }
            }
        }
    }

    // __0=player, __1=canBackOut
    private static bool OnSetReadyToEndTurnPrefix(object __instance, object __0, bool __1)
    {
        if (_inPrefix)
        {
            return true;
        }

        var squad = SquadController.Instance;
        if (!squad.IsInCombat || squad.SquadMembers.Count <= 1)
        {
            return true;
        }

        _inPrefix = true;
        try
        {
            int slot = ResolveSlotByPlayer(__0);
            if (slot < 0)
            {
                slot = squad.ActiveCharacterIndex;
            }

            if (!squad.SquadMembers[slot].HasEndedTurn)
            {
                squad.EndCharacterTurn(slot);
            }

            // 触发原生 PlayerEndedTurn 事件，保留按钮/UI 结算表现。
            TryInvokePlayerEndedTurnEvent(__instance, __0, __1);

            bool allSquadEnded = squad.AreAllAliveCharactersTurnEnded();
            if (allSquadEnded)
            {
                // 放行最后一个角色，让原生进入敌方回合。
                SingleDog.MainFile.Logger.Info("[EndTurnPatchV3] last squad member ended, allow native end-turn.");
                return true;
            }

            // 非最后角色：阻断原生结束整回合，并确保 native ready 集合不保留该玩家。
            TryRemoveNativeReady(__instance, __0);

            if (squad.ActiveCharacterIndex == slot)
            {
                bool switched = squad.SwitchToNextCombatCharacter();
                if (switched)
                {
                    NativePlayerSwitchBridge.EnsureSlotsBoundToRuntimePlayers();
                    bool nativeOk = NativePlayerSwitchBridge.SwitchToSquadIndex(squad.ActiveCharacterIndex);
                    if (!nativeOk)
                    {
                        nativeOk = NativePlayerSwitchBridge.SwitchToSquadIndex(squad.ActiveCharacterIndex);
                    }

                    // PlayerCmd.EndTurn already set CombatManager.PlayerActionsDisabled=true before this prefix runs.
                    // We blocked the native full end-turn, so we must re-enable actions for the next squad member.
                    TrySetPlayerActionsDisabled(__instance, enabled: false);

                    SingleDog.MainFile.Logger.Info($"[EndTurnPatchV3] switched to slot {squad.ActiveCharacterIndex}, nativeOk={nativeOk}, blocked native full end-turn.");
                }
            }

            return false;
        }
        catch (Exception ex)
        {
            SingleDog.MainFile.Logger.Warn($"[EndTurnPatchV3] prefix failed: {ex.Message}");
            return true;
        }
        finally
        {
            _inPrefix = false;
        }
    }

    private static void OnUndoReadyToEndTurnPostfix(object __0)
    {
        try
        {
            var squad = SquadController.Instance;
            if (!squad.IsInCombat || squad.SquadMembers.Count <= 1)
            {
                return;
            }

            int slot = ResolveSlotByPlayer(__0);
            if (slot >= 0 && slot < squad.SquadMembers.Count)
            {
                squad.SquadMembers[slot].HasEndedTurn = false;
                SingleDog.MainFile.Logger.Info($"[EndTurnPatchV3] undo end turn for slot {slot}.");
            }
        }
        catch (Exception ex)
        {
            SingleDog.MainFile.Logger.Warn($"[EndTurnPatchV3] undo postfix failed: {ex.Message}");
        }
    }

    private static void TryInvokePlayerEndedTurnEvent(object managerObj, object playerObj, bool canBackOut)
    {
        try
        {
            // event backing field (auto event)
            var field = managerObj.GetType().GetField("PlayerEndedTurn", BindingFlags.Instance | BindingFlags.NonPublic);
            if (field?.GetValue(managerObj) is Delegate d)
            {
                d.DynamicInvoke(playerObj, canBackOut);
            }
        }
        catch (Exception ex)
        {
            SingleDog.MainFile.Logger.Warn($"[EndTurnPatchV3] invoke PlayerEndedTurn event failed: {ex.Message}");
        }
    }

    private static void TryRemoveNativeReady(object managerObj, object playerObj)
    {
        try
        {
            var field = managerObj.GetType().GetField("_playersReadyToEndTurn", BindingFlags.Instance | BindingFlags.NonPublic);
            if (field?.GetValue(managerObj) is IEnumerable setObj)
            {
                var setType = setObj.GetType();
                var remove = setType.GetMethod("Remove", BindingFlags.Instance | BindingFlags.Public);
                remove?.Invoke(setObj, new[] { playerObj });
            }

            // 同步触发 unend 事件（按钮状态会恢复成可点）
            var unendedField = managerObj.GetType().GetField("PlayerUnendedTurn", BindingFlags.Instance | BindingFlags.NonPublic);
            if (unendedField?.GetValue(managerObj) is Delegate du)
            {
                du.DynamicInvoke(playerObj);
            }
        }
        catch (Exception ex)
        {
            SingleDog.MainFile.Logger.Warn($"[EndTurnPatchV3] remove native ready failed: {ex.Message}");
        }
    }

    private static void TrySetPlayerActionsDisabled(object managerObj, bool enabled)
    {
        try
        {
            var managerType = managerObj.GetType();
            var prop = managerType.GetProperty("PlayerActionsDisabled", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            if (prop?.CanWrite == true && prop.PropertyType == typeof(bool))
            {
                prop.SetValue(managerObj, enabled);
                SingleDog.MainFile.Logger.Info($"[EndTurnPatchV3] PlayerActionsDisabled -> {enabled}");
                return;
            }

            var field = managerType.GetField("_playerActionsDisabled", BindingFlags.NonPublic | BindingFlags.Instance)
                       ?? managerType.GetField("playerActionsDisabled", BindingFlags.NonPublic | BindingFlags.Instance);
            if (field != null && field.FieldType == typeof(bool))
            {
                field.SetValue(managerObj, enabled);
                SingleDog.MainFile.Logger.Info($"[EndTurnPatchV3] _playerActionsDisabled -> {enabled}");
            }
        }
        catch (Exception ex)
        {
            SingleDog.MainFile.Logger.Warn($"[EndTurnPatchV3] set PlayerActionsDisabled failed: {ex.Message}");
        }
    }

    private static int ResolveSlotByPlayer(object? playerObj)
    {
        if (playerObj == null)
        {
            return -1;
        }

        ulong? netId = GetPlayerNetId(playerObj);
        var squad = SquadController.Instance.SquadMembers;
        if (netId.HasValue)
        {
            for (int i = 0; i < squad.Count; i++)
            {
                if (squad[i].RuntimeNetId == netId.Value)
                {
                    return i;
                }
            }
        }

        for (int i = 0; i < squad.Count; i++)
        {
            if (ReferenceEquals(squad[i].PlayerInstance, playerObj))
            {
                return i;
            }
        }

        return -1;
    }

    private static ulong? GetPlayerNetId(object? playerObj)
    {
        if (playerObj == null)
        {
            return null;
        }

        var t = playerObj.GetType();
        var p = t.GetProperty("NetId", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                ?? t.GetProperty("Id", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        if (p?.GetValue(playerObj) is ulong pu)
        {
            return pu;
        }

        var f = t.GetField("netId", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                ?? t.GetField("id", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        if (f?.GetValue(playerObj) is ulong fu)
        {
            return fu;
        }

        return null;
    }
}
