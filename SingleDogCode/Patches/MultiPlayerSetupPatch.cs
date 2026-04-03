using HarmonyLib;
using SingleDog.Controllers;
using SingleDog.Data;
using SingleDog.Util;
using System;
using System.Linq;
using System.Reflection;
using Godot;

namespace SingleDog.Patches;

/// <summary>
/// 多玩家设置补丁 - 在战斗开始时创建额外的 Player 实例
/// </summary>
[HarmonyPatch]
public static class MultiPlayerSetupPatch
{
    /// <summary>
    /// 目标方法：CombatManager.SetUpCombat
    /// </summary>
    [HarmonyTargetMethod]
    public static MethodBase? TargetMethod()
    {
        try
        {
            var type = ReflectionHelper.FindType("MegaCrit.Sts2.Core.Combat.CombatManager");
            if (type == null)
            {
                SingleDog.MainFile.Logger.Error("MultiPlayerSetupPatch: 未找到 CombatManager 类型");
                return null;
            }

            var method = type.GetMethod("SetUpCombat",
                BindingFlags.Public |
                BindingFlags.Instance);

            if (method != null)
            {
                SingleDog.MainFile.Logger.Info($"MultiPlayerSetupPatch: 找到目标方法 {type.Name}.SetUpCombat");
                return method;
            }

            SingleDog.MainFile.Logger.Error("MultiPlayerSetupPatch: 未找到 SetUpCombat 方法");
            return null;
        }
        catch (Exception ex)
        {
            SingleDog.MainFile.Logger.Error($"MultiPlayerSetupPatch.TargetMethod 失败: {ex}");
            return null;
        }
    }

    /// <summary>
    /// SetUpCombat 前缀补丁 - 在战斗设置前添加额外玩家
    /// </summary>
    [HarmonyPrefix]
    public static void Prefix(object __instance, object state)
    {
        try
        {
            SingleDog.MainFile.Logger.Info("=== MultiPlayerSetupPatch.Prefix 被调用 ===");

            // 检查小队是否已配置
            if (!SquadController.Instance.SquadMembers.Any())
            {
                SingleDog.MainFile.Logger.Info("小队未配置，跳过多玩家设置");
                return;
            }

            // 获取 CombatState
            var combatState = state;
            if (combatState == null)
            {
                SingleDog.MainFile.Logger.Error("CombatState 为 null");
                return;
            }

            // 获取当前已存在的玩家数量
            var playersProperty = combatState.GetType().GetProperty("Players");
            if (playersProperty == null)
            {
                SingleDog.MainFile.Logger.Error("未找到 Players 属性");
                return;
            }

            var existingPlayers = playersProperty.GetValue(combatState) as System.Collections.IEnumerable;
            int existingCount = existingPlayers?.Cast<object>().Count() ?? 0;
            SingleDog.MainFile.Logger.Info($"当前已有玩家数量: {existingCount}");

            // 如果只有一个玩家（单人模式），需要添加额外玩家
            if (existingCount <= 1)
            {
                // 获取小队配置
                var squadSize = SquadController.Instance.SquadMembers.Count;
                SingleDog.MainFile.Logger.Info($"需要创建的小队规模: {squadSize}");

                // 创建额外玩家
                for (int i = 1; i < squadSize; i++) // 从1开始，因为0是默认玩家
                {
                    CreateAndAddPlayer(combatState, i);
                }

                // 建立 CharacterSlot 与 Player 的关联
                LinkSlotsToPlayers(combatState);
            }
        }
        catch (Exception ex)
        {
            SingleDog.MainFile.Logger.Error($"MultiPlayerSetupPatch.Prefix 失败: {ex}");
        }
    }

    /// <summary>
    /// 创建并添加 Player 到 CombatState
    /// </summary>
    private static void CreateAndAddPlayer(object combatState, int slotIndex)
    {
        try
        {
            SingleDog.MainFile.Logger.Info($"=== 创建额外玩家 {slotIndex} ===");

            var slot = SquadController.Instance.SquadMembers[slotIndex];
            var characterClass = slot.CharacterClass;

            // 获取 CharacterModel 类型
            var characterModelType = GetCharacterModelType(characterClass);
            if (characterModelType == null)
            {
                SingleDog.MainFile.Logger.Error($"未找到职业 {characterClass} 的 CharacterModel 类型");
                return;
            }

            // 调用 Player.CreateForNewRun<T>
            var playerType = ReflectionHelper.FindType("MegaCrit.Sts2.Core.Entities.Players.Player");
            if (playerType == null)
            {
                SingleDog.MainFile.Logger.Error("未找到 Player 类型");
                return;
            }

            // 获取 UnlockState
            var unlockState = GetUnlockState();
            if (unlockState == null)
            {
                SingleDog.MainFile.Logger.Error("无法获取 UnlockState");
                return;
            }

            // 创建 Player
            var createMethod = playerType.GetMethod("CreateForNewRun", new[] { characterModelType, unlockState.GetType(), typeof(ulong) });
            if (createMethod == null)
            {
                // 尝试泛型版本
                createMethod = playerType.GetMethods()
                    .FirstOrDefault(m => m.Name == "CreateForNewRun" && m.IsGenericMethod);

                if (createMethod != null)
                {
                    createMethod = createMethod.MakeGenericMethod(characterModelType);
                }
            }

            if (createMethod == null)
            {
                SingleDog.MainFile.Logger.Error("未找到 CreateForNewRun 方法");
                return;
            }

            // 生成唯一的 NetId
            ulong netId = (ulong)(1000 + slotIndex); // 使用1000+作为小队成员的NetId

            // 调用创建方法
            var player = createMethod.Invoke(null, new[] { unlockState, netId });
            if (player == null)
            {
                SingleDog.MainFile.Logger.Error("创建 Player 失败");
                return;
            }

            SingleDog.MainFile.Logger.Info($"成功创建 Player，NetId: {netId}");

            // 添加到 CombatState
            var addPlayerMethod = combatState.GetType().GetMethod("AddPlayer");
            if (addPlayerMethod == null)
            {
                SingleDog.MainFile.Logger.Error("未找到 AddPlayer 方法");
                return;
            }

            addPlayerMethod.Invoke(combatState, new[] { player });
            SingleDog.MainFile.Logger.Info($"成功将 Player {slotIndex} 添加到 CombatState");

            // 保存 Player 引用到 CharacterSlot
            slot.PlayerInstance = player;
        }
        catch (Exception ex)
        {
            SingleDog.MainFile.Logger.Error($"CreateAndAddPlayer 失败: {ex}");
        }
    }

    /// <summary>
    /// 建立 CharacterSlot 与 Player 的关联
    /// </summary>
    private static void LinkSlotsToPlayers(object combatState)
    {
        try
        {
            var playersProperty = combatState.GetType().GetProperty("Players");
            if (playersProperty == null) return;

            var players = playersProperty.GetValue(combatState) as System.Collections.IEnumerable;
            if (players == null) return;

            var playerList = players.Cast<object>().ToList();

            for (int i = 0; i < SquadController.Instance.SquadMembers.Count && i < playerList.Count; i++)
            {
                var slot = SquadController.Instance.SquadMembers[i];
                slot.PlayerInstance = playerList[i];

                // 设置 RunState
                var runStateProperty = combatState.GetType().GetProperty("RunState");
                if (runStateProperty != null)
                {
                    var runState = runStateProperty.GetValue(combatState);
                    var playerRunStateProperty = playerList[i].GetType().GetProperty("RunState");
                    playerRunStateProperty?.SetValue(playerList[i], runState);
                }

                SingleDog.MainFile.Logger.Info($"CharacterSlot {i} 已关联到 Player");
            }
        }
        catch (Exception ex)
        {
            SingleDog.MainFile.Logger.Error($"LinkSlotsToPlayers 失败: {ex}");
        }
    }

    /// <summary>
    /// 获取职业对应的 CharacterModel 类型
    /// </summary>
    private static Type? GetCharacterModelType(string characterClass)
    {
        var className = CharacterRosterHelper.NormalizeClassName(characterClass);

        // 在 MegaCrit.Sts2.Core.Models.Characters 命名空间下查找
        var fullTypeName = $"MegaCrit.Sts2.Core.Models.Characters.{className}";
        SingleDog.MainFile.Logger.Info($"查找 CharacterModel 类型: {fullTypeName}");

        var type = ReflectionHelper.FindType(fullTypeName);
        if (type == null)
        {
            SingleDog.MainFile.Logger.Error($"未找到类型: {fullTypeName}");
        }
        else
        {
            SingleDog.MainFile.Logger.Info($"找到类型: {type.FullName}");
        }

        return type;
    }

    /// <summary>
    /// 获取 UnlockState（从存档或创建新的）
    /// </summary>
    private static object? GetUnlockState()
    {
        try
        {
            // 尝试从 SaveManager 获取
            var saveManagerType = ReflectionHelper.FindType("MegaCrit.Sts2.Core.Saves.SaveManager");
            if (saveManagerType != null)
            {
                var instanceProperty = saveManagerType.GetProperty("Instance");
                if (instanceProperty != null)
                {
                    var instance = instanceProperty.GetValue(null);
                    var unlockStateProperty = saveManagerType.GetProperty("Progress");
                    if (unlockStateProperty != null)
                    {
                        var progress = unlockStateProperty.GetValue(instance);
                        var unlockStateProp = progress?.GetType().GetProperty("UnlockState");
                        if (unlockStateProp != null)
                        {
                            return unlockStateProp.GetValue(progress);
                        }
                    }
                }
            }

            // 创建新的 UnlockState
            var unlockStateType = ReflectionHelper.FindType("MegaCrit.Sts2.Core.Unlocks.UnlockState");
            if (unlockStateType != null)
            {
                return Activator.CreateInstance(unlockStateType);
            }

            return null;
        }
        catch (Exception ex)
        {
            SingleDog.MainFile.Logger.Error($"GetUnlockState 失败: {ex}");
            return null;
        }
    }
}
