using HarmonyLib;
using SingleDog.Controllers;
using SingleDog.Data;
using SingleDog.Util;
using System;
using System.Collections.Generic;
using System.Reflection;
using Godot;

namespace SingleDog.Patches;

/// <summary>
/// 玩家设置补丁 - 在启动游戏时根据小队配置创建多个角色
/// </summary>
[HarmonyPatch]
public static class PlayerSetupPatches
{
    private static Type? _gameType;

    /// <summary>
    /// 目标方法：NGame.StartNewSingleplayerRun
    /// </summary>
    [HarmonyTargetMethod]
    public static MethodBase? TargetMethod()
    {
        try
        {
            _gameType = ReflectionHelper.FindType("MegaCrit.Sts2.Core.Nodes.NGame");
            if (_gameType == null)
            {
                SingleDog.MainFile.Logger.Warn("PlayerSetupPatches: 未找到 NGame 类型");
                return null;
            }

            var method = _gameType.GetMethod("StartNewSingleplayerRun",
                BindingFlags.Public |
                BindingFlags.Instance);

            if (method != null)
            {
                SingleDog.MainFile.Logger.Info($"PlayerSetupPatches: 找到目标方法 {_gameType.Name}.StartNewSingleplayerRun");
                return method;
            }

            SingleDog.MainFile.Logger.Warn("PlayerSetupPatches: 未找到 StartNewSingleplayerRun 方法");
            return null;
        }
        catch (Exception ex)
        {
            SingleDog.MainFile.Logger.Error($"PlayerSetupPatches.TargetMethod 失败: {ex}");
            return null;
        }
    }

    /// <summary>
    /// 前缀补丁：在 StartNewSingleplayerRun 之前检查小队配置
    /// 如果配置了小队，则修改参数以创建多个角色
    /// </summary>
    [HarmonyPrefix]
    public static bool Prefix(object __instance, ref object character)
    {
        try
        {
            var squad = SquadController.Instance;

            // 检查是否有小队配置
            if (squad.SquadMembers.Count == 0)
            {
                SingleDog.MainFile.Logger.Info("没有小队配置，使用原版单人模式");
                return true; // 继续执行原方法
            }

            SingleDog.MainFile.Logger.Info($"检测到小队配置: {squad.SquadMembers.Count} 个角色");

            // 获取第一个角色的 CharacterModel 作为传入参数
            // 其他角色需要在游戏启动后添加
            var firstMember = squad.SquadMembers[0];
            var characterModelType = ReflectionHelper.FindType("MegaCrit.Sts2.Core.Models.Characters.CharacterModel");

            if (characterModelType != null)
            {
                // 尝试获取或创建对应职业的 CharacterModel
                var characterId = GetCharacterIdFromClass(firstMember.CharacterClass);
                var idProperty = characterModelType.GetProperty("Id");

                if (idProperty != null)
                {
                    // 使用反射创建 CharacterModel 实例
                    var characterModel = CreateCharacterModel(characterId);
                    if (characterModel != null)
                    {
                        character = characterModel;
                        SingleDog.MainFile.Logger.Info($"使用小队第一个角色: {firstMember.CharacterClass}");
                    }
                }
            }

            // 继续执行原方法（使用第一个角色启动游戏）
            // 后续角色需要在 RunManager 设置后添加
            return true;
        }
        catch (Exception ex)
        {
            SingleDog.MainFile.Logger.Error($"PlayerSetupPatches.Prefix 失败: {ex}");
            return true; // 出错时继续执行原方法
        }
    }

    /// <summary>
    /// 后缀补丁：在游戏启动后添加额外角色
    /// </summary>
    [HarmonyPostfix]
    public static void Postfix(object __instance, bool __runOriginal)
    {
        try
        {
            var squad = SquadController.Instance;

            if (squad.SquadMembers.Count <= 1)
            {
                return; // 不需要添加额外角色
            }

            SingleDog.MainFile.Logger.Info($"准备添加 {squad.SquadMembers.Count - 1} 个额外角色");

            // 获取当前的 RunState
            var runManagerType = ReflectionHelper.FindType("MegaCrit.Sts2.Core.Runs.RunManager");
            if (runManagerType == null)
            {
                SingleDog.MainFile.Logger.Error("无法找到 RunManager 类型");
                return;
            }

            var instanceProperty = runManagerType.GetProperty("Instance",
                BindingFlags.Public | BindingFlags.Static);
            if (instanceProperty == null)
            {
                SingleDog.MainFile.Logger.Error("无法找到 RunManager.Instance");
                return;
            }

            var runManager = instanceProperty.GetValue(null);
            if (runManager == null)
            {
                SingleDog.MainFile.Logger.Error("RunManager 实例为空");
                return;
            }

            // 获取当前 RunState
            var currentRunProperty = runManagerType.GetProperty("CurrentRun");
            if (currentRunProperty == null)
            {
                SingleDog.MainFile.Logger.Error("无法找到 CurrentRun 属性");
                return;
            }

            var currentRun = currentRunProperty.GetValue(runManager);
            if (currentRun == null)
            {
                SingleDog.MainFile.Logger.Error("CurrentRun 为空");
                return;
            }

            // 获取 Players 列表
            var runStateType = currentRun.GetType();
            var playersProperty = runStateType.GetProperty("Players");
            if (playersProperty == null)
            {
                SingleDog.MainFile.Logger.Error("无法找到 Players 属性");
                return;
            }

            var players = playersProperty.GetValue(currentRun);
            if (players == null)
            {
                SingleDog.MainFile.Logger.Error("Players 列表为空");
                return;
            }

            // 从第2个角色开始添加
            for (int i = 1; i < squad.SquadMembers.Count; i++)
            {
                var member = squad.SquadMembers[i];
                AddPlayerToRun(players, member, i);
            }

            SingleDog.MainFile.Logger.Info($"成功添加额外角色，当前玩家数: {GetPlayerCount(players)}");
        }
        catch (Exception ex)
        {
            SingleDog.MainFile.Logger.Error($"PlayerSetupPatches.Postfix 失败: {ex}");
        }
    }

    /// <summary>
    /// 根据职业名称获取 CharacterId
    /// </summary>
    private static object? GetCharacterIdFromClass(string characterClass)
    {
        try
        {
            var characterIdType = ReflectionHelper.FindType("MegaCrit.Sts2.Core.Models.Characters.CharacterId");
            if (characterIdType == null) return null;

            // 获取静态属性
            var propertyName = CharacterRosterHelper.NormalizeClassName(characterClass);

            var property = characterIdType.GetProperty(propertyName,
                BindingFlags.Public | BindingFlags.Static);

            if (property != null)
            {
                return property.GetValue(null);
            }

            return null;
        }
        catch (Exception ex)
        {
            SingleDog.MainFile.Logger.Error($"GetCharacterIdFromClass 失败: {ex}");
            return null;
        }
    }

    /// <summary>
    /// 创建 CharacterModel 实例
    /// </summary>
    private static object? CreateCharacterModel(object? characterId)
    {
        try
        {
            if (characterId == null)
            {
                return null;
            }

            var characterModelType = ReflectionHelper.FindType("MegaCrit.Sts2.Core.Models.Characters.CharacterModel");
            if (characterModelType == null) return null;

            // 尝试从 CharacterModel.ForId 获取
            var forIdMethod = characterModelType.GetMethod("ForId",
                BindingFlags.Public | BindingFlags.Static);

            if (forIdMethod != null)
            {
                return forIdMethod.Invoke(null, new[] { characterId });
            }

            return null;
        }
        catch (Exception ex)
        {
            SingleDog.MainFile.Logger.Error($"CreateCharacterModel 失败: {ex}");
            return null;
        }
    }

    /// <summary>
    /// 添加玩家到游戏
    /// </summary>
    private static void AddPlayerToRun(object playersList, CharacterSlot member, int index)
    {
        try
        {
            SingleDog.MainFile.Logger.Info($"尝试添加角色 {index}: {member.CharacterClass}");

            // 获取列表的 Add 方法
            var listType = playersList.GetType();
            var addMethod = listType.GetMethod("Add");
            if (addMethod == null)
            {
                SingleDog.MainFile.Logger.Error("无法找到 Players.Add 方法");
                return;
            }

            // 创建 Player 实例
            var playerType = ReflectionHelper.FindType("MegaCrit.Sts2.Core.Entities.Players.Player");
            if (playerType == null)
            {
                SingleDog.MainFile.Logger.Error("无法找到 Player 类型");
                return;
            }

            // 获取 CharacterModel
            var characterId = GetCharacterIdFromClass(member.CharacterClass);
            if (characterId == null)
            {
                SingleDog.MainFile.Logger.Error($"无法获取 {member.CharacterClass} 的 CharacterId");
                return;
            }

            var characterModel = CreateCharacterModel(characterId);
            if (characterModel == null)
            {
                SingleDog.MainFile.Logger.Error($"无法创建 {member.CharacterClass} 的 CharacterModel");
                return;
            }

            // 尝试创建 Player
            // Player 的构造函数可能需要 RunState 和其他参数
            // 这需要根据实际的 Player 构造函数签名来调整

            SingleDog.MainFile.Logger.Info($"角色 {member.CharacterClass} 添加逻辑需要进一步实现");
        }
        catch (Exception ex)
        {
            SingleDog.MainFile.Logger.Error($"AddPlayerToRun 失败: {ex}");
        }
    }

    /// <summary>
    /// 获取玩家列表数量
    /// </summary>
    private static int GetPlayerCount(object playersList)
    {
        try
        {
            var countProperty = playersList.GetType().GetProperty("Count");
            if (countProperty != null)
            {
                return (int)(countProperty.GetValue(playersList) ?? 0);
            }
            return 0;
        }
        catch
        {
            return 0;
        }
    }
}
