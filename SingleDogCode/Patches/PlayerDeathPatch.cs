using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Players;
using SingleDog.Controllers;
using SingleDog.Policies;
using SingleDog.Services;
using System;
using System.Reflection;

namespace SingleDog.Patches;

/// <summary>
/// 角色死亡处理补丁 - 同步死亡状态并处理相关逻辑
/// </summary>
[HarmonyPatch]
public static class PlayerDeathPatch
{
    [HarmonyTargetMethod]
    public static MethodBase? TargetMethod()
    {
        var type = AccessTools.TypeByName("MegaCrit.Sts2.Core.Combat.CombatManager");
        return type?.GetMethod("HandlePlayerDeath", BindingFlags.Public | BindingFlags.Instance);
    }

    [HarmonyPostfix]
    public static void Postfix(object __instance, Player player)
    {
        try
        {
            var squad = SquadController.Instance;
            if (!squad.IsInCombat)
            {
                return;
            }

            // 找到对应的角色槽位
            int slotIndex = SquadPlayerResolverService.FindSquadSlotIndex(player.NetId);
            if (slotIndex < 0 || slotIndex >= squad.SquadMembers.Count)
            {
                SingleDog.MainFile.Logger.Warn($"[PlayerDeath] Could not find slot for player {player.NetId}");
                return;
            }

            var character = squad.SquadMembers[slotIndex];

            // 同步死亡状态
            if (character.IsAlive)
            {
                character.CurrentHealth = 0;
                SingleDog.MainFile.Logger.Info($"[PlayerDeath] Character {character.DisplayName} (slot {slotIndex}) marked as dead");
            }

            // 死亡角色视为已结束回合
            if (!character.HasEndedTurn)
            {
                character.HasEndedTurn = true;
                SingleDog.MainFile.Logger.Info($"[PlayerDeath] Character {character.DisplayName} marked as turn ended (died)");
            }

            // 触发死亡事件
            squad.InvokeCharacterDied(slotIndex, character);

            // 如果死亡的是当前活跃角色，自动切换到下一个存活角色
            if (squad.ActiveCharacterIndex == slotIndex)
            {
                SingleDog.MainFile.Logger.Info($"[PlayerDeath] Active character died, switching to next alive character");

                // 先尝试切换到下一个战斗就绪的角色
                bool switched = squad.SwitchToNextCombatCharacter();

                if (!switched)
                {
                    // 如果没有战斗就绪的角色（都结束回合或死亡），尝试切换到任意存活角色
                    for (int i = 1; i <= squad.SquadMembers.Count; i++)
                    {
                        int nextIndex = (slotIndex + i) % squad.SquadMembers.Count;
                        if (squad.SquadMembers[nextIndex].IsAlive)
                        {
                            switched = squad.SwitchToCharacter(nextIndex);
                            break;
                        }
                    }
                }

                if (switched)
                {
                    NativePlayerSwitchBridge.EnsureSlotsBoundToRuntimePlayers();
                    NativePlayerSwitchBridge.SwitchToSquadIndex(squad.ActiveCharacterIndex);
                    // 重置 PlayerActionsDisabled，让新角色可以正常操作
                    TrySetPlayerActionsDisabled(__instance, enabled: false);
                    SingleDog.MainFile.Logger.Info($"[PlayerDeath] Switched to slot {squad.ActiveCharacterIndex}, actions enabled");
                }
                else
                {
                    SingleDog.MainFile.Logger.Warn($"[PlayerDeath] No alive character to switch to!");
                }
            }

            // 检查是否所有存活角色都已结束回合（可能死亡触发了回合结束）
            if (CharacterSwitchPolicy.AreAllAliveCharactersTurnEnded(squad.SquadMembers))
            {
                SingleDog.MainFile.Logger.Info($"[PlayerDeath] All alive characters have ended turn after death");
            }
        }
        catch (Exception ex)
        {
            SingleDog.MainFile.Logger.Error($"[PlayerDeath] Postfix failed: {ex}");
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
                SingleDog.MainFile.Logger.Info($"[PlayerDeath] PlayerActionsDisabled -> {enabled}");
                return;
            }

            var field = managerType.GetField("_playerActionsDisabled", BindingFlags.NonPublic | BindingFlags.Instance)
                       ?? managerType.GetField("playerActionsDisabled", BindingFlags.NonPublic | BindingFlags.Instance);
            if (field != null && field.FieldType == typeof(bool))
            {
                field.SetValue(managerObj, enabled);
                SingleDog.MainFile.Logger.Info($"[PlayerDeath] _playerActionsDisabled -> {enabled}");
            }
        }
        catch (Exception ex)
        {
            SingleDog.MainFile.Logger.Warn($"[PlayerDeath] Set PlayerActionsDisabled failed: {ex.Message}");
        }
    }
}
